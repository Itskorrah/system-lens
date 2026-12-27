namespace SystemLens.Core.Machine;

public static class CommandLine
{
    /// <summary>
    /// Finds the program in a startup command. An unquoted path with spaces is ambiguous, so it tries each
    /// possible ending the way Windows does and takes the first that exists.
    /// </summary>
    public static string? ExecutablePath(string command, Func<string, bool> exists)
    {
        string text = Environment.ExpandEnvironmentVariables(command).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }

        for (int space = text.IndexOf(' ', StringComparison.Ordinal); space > 0; space = text.IndexOf(' ', space + 1))
        {
            string candidate = text[..space];
            if (exists(candidate))
            {
                return candidate;
            }

            if (exists(candidate + ".exe"))
            {
                return candidate + ".exe";
            }
        }

        if (exists(text))
        {
            return text;
        }

        int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? text[..(exe + 4)] : text.Split(' ')[0];
    }
}
