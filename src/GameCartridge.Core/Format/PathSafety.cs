namespace GameCartridge.Core.Format;

/// <summary>
/// Ensures that file references in <c>cartridge.json</c> stay inside the <c>GCART</c> folder.
/// </summary>
public static class PathSafety
{
    /// <summary>
    /// Returns true when <paramref name="relativePath"/> is a plain relative reference:
    /// no drive letter, no UNC/rooted path, no <c>..</c> segment, no invalid characters.
    /// </summary>
    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;

        var path = relativePath.Trim();

        if (path.Length > 128)
            return false;

        if (path.StartsWith('\\') || path.StartsWith('/'))
            return false;

        // Drive letters ("A:"), alternate data streams ("x.jpg:evil") and URIs ("file://").
        if (path.Contains(':'))
            return false;

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0)
            return false;

        var segments = path.Split(['\\', '/'], StringSplitOptions.None);
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
                return false;

            // Windows silently strips trailing dots/spaces, which can be used to alias names.
            if (segment.EndsWith('.') || segment.EndsWith(' '))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Resolves <paramref name="relativePath"/> against <paramref name="baseFolder"/> and returns null
    /// if the result would escape it.
    /// </summary>
    public static string? Resolve(string baseFolder, string relativePath)
    {
        if (!IsSafeRelativePath(relativePath))
            return null;

        var root = Path.GetFullPath(baseFolder);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;

        var full = Path.GetFullPath(Path.Combine(root, relativePath.Trim()));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
