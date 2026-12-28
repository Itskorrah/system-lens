using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace SystemLens.Windows.Native;

[GeneratedComInterface]
[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
internal partial interface IShellItem
{
    void BindToHandler(nint context, in Guid handler, in Guid iid, out nint result);
    void GetParent(out IShellItem parent);
    void GetDisplayName(uint form, out nint name);
    void GetAttributes(uint mask, out uint attributes);
    void Compare(IShellItem other, uint hint, out int order);
}

[GeneratedComInterface]
[Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
internal partial interface IFileOperation
{
    void Advise(IFileOperationProgressSink sink, out uint cookie);
    void Unadvise(uint cookie);
    void SetOperationFlags(uint flags);
    void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
    void SetProgressDialog(nint dialog);
    void SetProperties(nint properties);
    void SetOwnerWindow(nint window);
    void ApplyPropertiesToItem(IShellItem item);
    void ApplyPropertiesToItems(nint items);
    void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, nint sink);
    void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
    void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, nint sink);
    void MoveItems(nint items, IShellItem destination);
    void CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, nint sink);
    void CopyItems(nint items, IShellItem destination);
    void DeleteItem(IShellItem item, nint sink);
    void DeleteItems(nint items);
    void NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, nint sink);
    [PreserveSig] int PerformOperations();
    void GetAnyOperationsAborted(out int aborted);
}

[GeneratedComInterface]
[Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
internal partial interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
    [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint created);
    [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, nint name);
    [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created);
    [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, nint name);
    [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created);
    [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
    [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created);
    [PreserveSig] int PreNewItem(uint flags, nint destination, nint name);
    [PreserveSig] int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

/// <summary>
/// Lets a delete go ahead only when the shell says it will use the Recycle Bin, and notes where the item
/// went. The shell sets the recycle flag per item, after it has checked the bin's size limit and the drive.
/// </summary>
/// <param name="onlyAsk">Stops every delete, so that the shell only says what it would have done.</param>
[GeneratedComClass]
internal sealed partial class RecycleOnlySink(bool onlyAsk = false) : IFileOperationProgressSink
{
    private const uint DeleteRecycleIfPossible = 0x80;
    private const int Ok = 0;
    private const int Abort = unchecked((int)0x8000_4004);

    public bool WouldDeletePermanently { get; private set; }
    public bool WouldRecycle { get; private set; }
    public int? DeleteResult { get; private set; }
    public string? RecycledPath { get; private set; }

    public int PreDeleteItem(uint flags, IShellItem item)
    {
        if ((flags & DeleteRecycleIfPossible) != 0)
        {
            WouldRecycle = true;
            return onlyAsk ? Abort : Ok;
        }

        WouldDeletePermanently = true;
        return Abort;
    }

    public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created)
    {
        DeleteResult = result;
        RecycledPath = created is null ? null : Shell32.FileSystemPath(created);
        return Ok;
    }

    public int StartOperations() => Ok;
    public int FinishOperations(int result) => Ok;
    public int PreRenameItem(uint flags, nint item, nint name) => Ok;
    public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => Ok;
    public int PreMoveItem(uint flags, nint item, nint destination, nint name) => Ok;
    public int PostMoveItem(uint flags, nint item, nint destination, nint name, int result, nint created) => Ok;
    public int PreCopyItem(uint flags, nint item, nint destination, nint name) => Ok;
    public int PostCopyItem(uint flags, nint item, nint destination, nint name, int result, nint created) => Ok;
    public int PreNewItem(uint flags, nint destination, nint name) => Ok;
    public int PostNewItem(uint flags, nint destination, nint name, nint template, uint attributes, int result, nint created) => Ok;
    public int UpdateProgress(uint total, uint done) => Ok;
    public int ResetTimer() => Ok;
    public int PauseTimer() => Ok;
    public int ResumeTimer() => Ok;
}

internal static partial class Shell32
{
    private const uint DisplayFileSystemPath = 0x8005_8000;
    private const uint ContextInProcess = 1;

    private const uint Silent = 0x4;
    private const uint NoConfirmation = 0x10;
    private const uint AllowUndo = 0x40;
    private const uint NoErrorUi = 0x400;
    // Without this, recycling page.htm would also take the page_files folder, which the user never saw in the plan.
    private const uint NoConnectedElements = 0x2000;
    private const uint RecycleOnDelete = 0x0008_0000;
    private const uint EarlyFailure = 0x0010_0000;

    private static readonly Guid FileOperationClass = new("3ad05575-8857-4850-9277-11b85bdb8e09");

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out IShellItem item);

    [LibraryImport("shell32")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid iid, out IFileOperation instance);

    /// <summary>
    /// Starts a move to the Recycle Bin that is always stopped before anything happens, and returns what Windows would
    /// have done, or null when it did not get that far. Must run on an STA thread.
    /// </summary>
    public static bool? WouldRecycle(string path)
    {
        // As long as this handle is open Windows cannot delete or move the item, even if it ignored the answer to stop.
        using Microsoft.Win32.SafeHandles.SafeFileHandle hold = Kernel32.HoldInPlace(path);
        var sink = new RecycleOnlySink(onlyAsk: true);
        _ = Perform(path, sink);
        return sink.WouldRecycle ? true : sink.WouldDeletePermanently ? false : null;
    }

    private static int Perform(string path, RecycleOnlySink sink)
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(FileOperationClass, 0, ContextInProcess, typeof(IFileOperation).GUID, out IFileOperation operation));
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out IShellItem item));
        operation.SetOperationFlags(Silent | NoConfirmation | AllowUndo | NoErrorUi | NoConnectedElements | RecycleOnDelete | EarlyFailure);
        operation.Advise(sink, out uint cookie);
        operation.DeleteItem(item, 0);
        int result = operation.PerformOperations();
        operation.Unadvise(cookie);
        GC.KeepAlive(sink);
        return result;
    }

    /// <summary>Moves one item to the Recycle Bin and returns where it is now. Must run on an STA thread.</summary>
    public static string Recycle(string path)
    {
        var sink = new RecycleOnlySink();
        int result = Perform(path, sink);
        if (sink.WouldDeletePermanently)
        {
            throw new IOException("Windows would delete this permanently instead of using the Recycle Bin, so it was left alone.");
        }

        if (sink.DeleteResult is < 0 || result < 0)
        {
            int error = sink.DeleteResult is < 0 ? sink.DeleteResult.Value : result;
            throw new IOException(Describe(error), error);
        }

        return sink.RecycledPath ?? throw new IOException("Windows did not report where the item went.");
    }

    /// <summary>The shell has its own error codes, which are not Win32 codes even though they look similar.</summary>
    internal static string Describe(int error) => (uint)error switch
    {
        0x8027_0000 or 0x8027_0001 => "Windows cancelled the operation.",
        0x8027_0002 or 0x8027_0021 or 0x8027_0022 => "Windows does not allow you to move this.",
        0x8027_0027 or 0x8027_0028 => "Another program is using it, or something inside it. Close that program and try again.",
        >= 0x8007_0000 and <= 0x8007_FFFF => Marshal.GetPInvokeErrorMessage(error & 0xFFFF),
        _ => "Windows could not move it (code 0x" + error.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ").",
    };

    public static string? KnownFolder(Guid id)
    {
        int result = SHGetKnownFolderPath(id, 0, 0, out nint text);
        string? path = result == 0 ? Marshal.PtrToStringUni(text) : null;
        Marshal.FreeCoTaskMem(text);
        return path;
    }

    public static string? FileSystemPath(IShellItem item)
    {
        try
        {
            item.GetDisplayName(DisplayFileSystemPath, out nint name);
            string? path = Marshal.PtrToStringUni(name);
            Marshal.FreeCoTaskMem(name);
            return path;
        }
        catch (COMException)
        {
            return null;
        }
    }
}
