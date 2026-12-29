using System.Runtime.CompilerServices;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Gaming;

/// <summary>
/// Follows each frame from the app to the screen. Windows gives a frame of a modern swap chain a token, and writes an event
/// when it takes the frame for the next picture and when it lets go of it. Together with the moments at which the display
/// starts a new picture, that shows which frames were seen and when. ADR 15 describes the order of these events.
/// </summary>
internal sealed unsafe class ScreenWatch(Action<int, FrameFate, ScreenPath, double?> settle)
{
    public const ushort TokenMade = 201;
    public const ushort TokenChanged = 301;
    public const ushort NewPicture = 17;
    public const ushort NewPictureOfPlanes = 273;
    public const ushort Flip = 116;
    public const ushort FlipOfPlanes = 259;
    private const uint TakenForPicture = 3;
    private const uint LetGo = 6;
    private const double SamePicture = 0.0005; // Windows reports a new picture in two ways, a few microseconds apart.
    private const int MostTokens = 4096;

    private readonly Dictionary<(ulong Surface, uint Count, ulong Bind), Token> _tokens = [];
    private readonly Dictionary<ulong, Surface> _surfaces = [];
    private ulong _adapter;
    private bool _hasManyAdapters;
    private bool _sawFlip;
    private double _lastPicture;

    /// <summary>The number that Windows gives the display with the app. Below zero while it is not known.</summary>
    public int Display { get; set; } = -1;

    internal sealed class Token(double at, uint sync, bool mayTear)
    {
        public double At => at;
        public bool Waits => sync > 0;
        public bool MayTear => mayTear;

        /// <summary>Where the frame is in the list. Below zero until Windows has taken it.</summary>
        public int Index { get; set; } = -1;
        public bool IsTaken { get; set; }
        public (FrameFate Fate, ScreenPath Path, double? Delay)? Outcome { get; set; }
    }

    private sealed class Surface
    {
        /// <summary>Taken for the next picture that Windows puts together, but not on its way to the display.</summary>
        public Token? Waiting { get; set; }

        /// <summary>On the way to the display, which shows one with each new picture.</summary>
        public Queue<(Token Token, ScreenPath Path)> Coming { get; } = new();
    }

    /// <summary>The app has made a frame and is still inside the call that hands it over.</summary>
    public Token? Made(TraceNative.EventRecord* record, double at, uint sync, bool mayTear)
    {
        if (record->Version != 1 || record->DataLength < 44 || (record->Flags & TraceNative.HeaderIs32Bit) != 0)
        {
            return null; // Another version of Windows may order the fields differently. Then nothing is claimed.
        }

        if (_tokens.Count >= MostTokens)
        {
            _tokens.Clear();
        }

        // Token, object, index, count, surface, binding.
        byte* data = record->Data;
        return _tokens[(Unsafe.ReadUnaligned<ulong>(data + 28), (uint)Unsafe.ReadUnaligned<ulong>(data + 20), Unsafe.ReadUnaligned<ulong>(data + 36))] = new Token(at, sync, mayTear);
    }

    /// <summary>The frame has its place in the list, so what is known about it can be written there.</summary>
    public void Placed(Token token, int index)
    {
        token.Index = index;
        if (token.Outcome is { } outcome)
        {
            settle(index, outcome.Fate, outcome.Path, outcome.Delay);
        }
    }

    public void Changed(TraceNative.EventRecord* record, double at)
    {
        if (record->Version != 1 || record->DataLength < 52)
        {
            return;
        }

        // Object, index, count, fence, state, direct, skips, surface, binding.
        byte* data = record->Data;
        uint state = Unsafe.ReadUnaligned<uint>(data + 24);
        if (state is not (TakenForPicture or LetGo))
        {
            return;
        }

        ulong id = Unsafe.ReadUnaligned<ulong>(data + 36);
        (ulong, uint, ulong) key = (id, Unsafe.ReadUnaligned<uint>(data + 12), Unsafe.ReadUnaligned<ulong>(data + 44));
        if (!_tokens.TryGetValue(key, out Token? token))
        {
            return;
        }

        if (state == LetGo)
        {
            _tokens.Remove(key);
            if (!token.IsTaken)
            {
                Settle(token, FrameFate.Dropped, ScreenPath.Unknown, null);
            }

            return;
        }

        token.IsTaken = true;
        bool isDirect = Unsafe.ReadUnaligned<uint>(data + 28) != 0;
        if (!_surfaces.TryGetValue(id, out Surface? surface))
        {
            _surfaces[id] = surface = new Surface();
        }

        if (!isDirect)
        {
            // Of several frames in one picture only the newest is seen. Without any sign of the display nothing can be said.
            if (surface.Waiting is { } older)
            {
                Settle(older, _sawFlip ? FrameFate.Dropped : FrameFate.Unknown, ScreenPath.Composed, null);
            }

            surface.Waiting = token;
        }
        else if (token.MayTear && !token.Waits)
        {
            Settle(token, FrameFate.Shown, ScreenPath.Direct, at - token.At);
        }
        else
        {
            // Frames that wait for the display queue up. Those that do not wait replace the one before.
            while (!token.Waits && surface.Coming.TryDequeue(out (Token Token, ScreenPath Path) older))
            {
                Settle(older.Token, FrameFate.Dropped, older.Path, null);
            }

            surface.Coming.Enqueue((token, ScreenPath.Direct));
        }
    }

    /// <summary>Windows sent a picture that it had put together towards a display.</summary>
    public void Flipped(TraceNative.EventRecord* record)
    {
        if (record->DataLength < 12 || Unsafe.ReadUnaligned<int>(record->Data + 8) != Display)
        {
            return;
        }

        _sawFlip = true;
        foreach (Surface surface in _surfaces.Values)
        {
            if (surface.Waiting is { } token)
            {
                surface.Waiting = null;
                surface.Coming.Enqueue((token, ScreenPath.Composed));
            }
        }
    }

    /// <summary>A display started to draw a new picture.</summary>
    public void Drew(TraceNative.EventRecord* record, double at)
    {
        int offset = 20;
        if (record->Id == NewPictureOfPlanes && record->DataLength >= 12)
        {
            offset = 12 + (8 * (int)Math.Min(64, Unsafe.ReadUnaligned<uint>(record->Data + 8)));
        }

        if (record->DataLength < offset + 4 || Unsafe.ReadUnaligned<int>(record->Data + offset) != Display)
        {
            return;
        }

        // Each graphics card counts its displays from zero. With displays on two of them, nothing tells which one this is.
        ulong adapter = Unsafe.ReadUnaligned<ulong>(record->Data);
        _hasManyAdapters |= _adapter != 0 && _adapter != adapter;
        _adapter = adapter;
        if (at - _lastPicture < SamePicture)
        {
            return;
        }

        _lastPicture = at;
        foreach (Surface surface in _surfaces.Values)
        {
            if (surface.Coming.TryDequeue(out (Token Token, ScreenPath Path) shown))
            {
                Settle(shown.Token, FrameFate.Shown, shown.Path, at - shown.Token.At);
            }
        }
    }

    private void Settle(Token token, FrameFate fate, ScreenPath path, double? delaySeconds)
    {
        if (_hasManyAdapters)
        {
            fate = FrameFate.Unknown;
            delaySeconds = null;
        }

        double? delay = delaySeconds is >= 0 and < 1 ? delaySeconds * 1000 : null;
        token.Outcome = (fate, path, delay);
        if (token.Index >= 0)
        {
            settle(token.Index, fate, path, delay);
        }
    }
}

/// <summary>A growing list of frames that never copies what it holds, because hours of a game are tens of megabytes.</summary>
internal sealed class FrameList
{
    private const int PartLength = 1 << 15;
    private readonly List<Frame[]> _parts = [];

    public int Count { get; private set; }

    public ref Frame this[int index] => ref _parts[index / PartLength][index % PartLength];

    public int Add(Frame frame)
    {
        if (Count == _parts.Count * PartLength)
        {
            _parts.Add(new Frame[PartLength]);
        }

        this[Count] = frame;
        return Count++;
    }

    public Frame[] ToArray()
    {
        var all = new Frame[Count];
        for (int i = 0; i < _parts.Count; i++)
        {
            Array.Copy(_parts[i], 0, all, i * PartLength, Math.Min(PartLength, Count - (i * PartLength)));
        }

        return all;
    }
}
