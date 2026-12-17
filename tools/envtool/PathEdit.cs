using System;
using System.Linq;

/// <summary>Pure PATH editing, so it can be tested without touching the registry.</summary>
public static class PathEdit
{
    static string Clean(string dir) => dir.Trim().TrimEnd('\\', '/');
    static bool Same(string a, string b) => string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);

    public static bool Contains(string path, string dir) =>
        !string.IsNullOrEmpty(path) && path.Split(';').Any(p => p.Length > 0 && Same(Environment.ExpandEnvironmentVariables(p), dir));

    public static string Add(string path, string dir)
    {
        if (Contains(path, dir)) return path;
        return string.IsNullOrEmpty(path) ? dir : path.TrimEnd(';') + ";" + dir;
    }

    public static string Remove(string path, string dir) =>
        string.Join(";", (path ?? "").Split(';').Where(p => p.Length > 0 && !Same(Environment.ExpandEnvironmentVariables(p), dir)));
}
