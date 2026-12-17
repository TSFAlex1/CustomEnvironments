// Option parsing and console output shared by every command.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>Thrown for mistakes in how the tool was used; printed without a stack trace.</summary>
sealed class UsageException : Exception
{
    public readonly bool ShowHelp;
    public UsageException(string message, bool showHelp = false) : base(message) { ShowHelp = showHelp; }
}

sealed class Options
{
    // name -> takes a value. A short form is listed in Shorts.
    static readonly Dictionary<string, bool> Known = new Dictionary<string, bool>
    {
        { "assets", true }, { "game", true }, { "out", true }, { "template", true }, { "author", true }, { "id", true }, { "name", true },
        { "dir", true }, { "events", true }, { "fallback", true }, { "beat", true }, { "width", true }, { "height", true }, { "size", true },
        { "color", true }, { "color2", true }, { "seed", true }, { "camera", true }, { "look", true }, { "fov", true }, { "format", true },
        { "strict", false }, { "json", false }, { "quiet", false }, { "verbose", false }, { "no-color", false }, { "force", false },
        { "help", false }, { "version", false }, { "install", false }, { "remove", false }, { "check", false }, { "all", false },
        { "dry-run", false }, { "no-validate", false }, { "keep", false },
    };

    static readonly Dictionary<char, string> Shorts = new Dictionary<char, string>
    {
        { 'o', "out" }, { 'q', "quiet" }, { 'v', "verbose" }, { 'f', "force" }, { 'h', "help" }, { 't', "template" }, { 'j', "json" }, { 's', "strict" },
    };

    readonly Dictionary<string, string> values = new Dictionary<string, string>();
    readonly HashSet<string> flags = new HashSet<string>();
    public readonly List<string> Args = new List<string>();

    public static Options Parse(IEnumerable<string> args)
    {
        var o = new Options();
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (a == "--") { o.Args.AddRange(list.Skip(i + 1)); break; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var eq = a.IndexOf('=');
                var name = eq > 0 ? a.Substring(2, eq - 2) : a.Substring(2);
                string inline = eq > 0 ? a.Substring(eq + 1) : null;
                o.Set(name, inline, list, ref i);
            }
            else if (a.Length > 1 && a[0] == '-' && !char.IsDigit(a[1]) && a[1] != '.')
            {
                // -f, -o file, or several flags together: -qv
                for (var k = 1; k < a.Length; k++)
                {
                    if (!Shorts.TryGetValue(a[k], out var name)) throw new UsageException("Unknown option -" + a[k], true);
                    if (Known[name])
                    {
                        string inline = k + 1 < a.Length ? a.Substring(k + 1) : null;
                        o.Set(name, inline, list, ref i);
                        break;
                    }
                    o.flags.Add(name);
                }
            }
            else o.Args.Add(a);
        }
        return o;
    }

    void Set(string name, string inline, List<string> list, ref int i)
    {
        if (!Known.TryGetValue(name, out var takesValue)) throw new UsageException("Unknown option --" + name, true);
        if (!takesValue)
        {
            if (inline != null) throw new UsageException("--" + name + " does not take a value");
            flags.Add(name);
            return;
        }
        if (inline == null)
        {
            if (i + 1 >= list.Count) throw new UsageException("--" + name + " needs a value");
            inline = list[++i];
        }
        values[name] = inline;
    }

    public bool Flag(string name) => flags.Contains(name);
    public string Value(string name) => values.TryGetValue(name, out var v) ? v : null;
    public bool Has(string name) => flags.Contains(name) || values.ContainsKey(name);

    public int Int(string name, int fallback)
    {
        var v = Value(name);
        if (v == null) return fallback;
        if (!int.TryParse(v, out var n)) throw new UsageException("--" + name + " must be a whole number");
        return n;
    }

    public float Float(string name, float fallback)
    {
        var v = Value(name);
        if (v == null) return fallback;
        if (!float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
            throw new UsageException("--" + name + " must be a number");
        return n;
    }

    public string Arg(int index, string what)
    {
        if (index >= Args.Count) throw new UsageException("Missing " + what, true);
        return Args[index];
    }
}

static class Out
{
    public static bool Color, Quiet, Verbose, Json;

    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int handle);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll")] static extern bool SetConsoleMode(IntPtr handle, uint mode);

    public static void Setup(Options o)
    {
        Quiet = o.Flag("quiet");
        Verbose = o.Flag("verbose");
        Json = o.Flag("json");
        Color = !o.Flag("no-color") && Environment.GetEnvironmentVariable("NO_COLOR") == null && !Console.IsOutputRedirected && !Json && EnableVirtualTerminal();
    }

    static bool EnableVirtualTerminal()
    {
        try
        {
            var handle = GetStdHandle(-11);
            return GetConsoleMode(handle, out var mode) && SetConsoleMode(handle, mode | 0x0004);
        }
        catch { return false; }
    }

    static string Paint(string code, string text) => Color ? "\u001b[" + code + "m" + text + "\u001b[0m" : text;
    public static string Red(string t) => Paint("31", t);
    public static string Green(string t) => Paint("32", t);
    public static string Yellow(string t) => Paint("33", t);
    public static string Cyan(string t) => Paint("36", t);
    public static string Bold(string t) => Paint("1", t);
    public static string Dim(string t) => Paint("90", t);

    /// <summary>Normal output; hidden by --quiet and by --json.</summary>
    public static void Say(string text = "") { if (!Quiet && !Json) Console.WriteLine(text); }
    public static void Detail(string text) { if (Verbose && !Json) Console.WriteLine(Dim(text)); }
    public static void Ok(string text) => Say(Green("ok ") + text);
    public static void Note(string text) => Say(Cyan("-- ") + text);
    public static void Warn(string text) { if (!Json) Console.Error.WriteLine(Yellow("warning: ") + text); }
    public static void Error(string text) { if (!Json) Console.Error.WriteLine(Red("error: ") + text); }

    public static void Result(object value)
    {
        Console.WriteLine(JsonConvert.SerializeObject(value, Formatting.Indented));
    }

    public static string Table(IEnumerable<string[]> rows)
    {
        var list = rows.ToList();
        if (list.Count == 0) return "";
        var widths = Enumerable.Range(0, list.Max(r => r.Length)).Select(c => list.Max(r => c < r.Length ? r[c].Length : 0)).ToArray();
        return string.Join("\n", list.Select(r => "  " + string.Join("  ", r.Select((cell, c) => c == r.Length - 1 ? cell : cell.PadRight(widths[c])))));
    }

    public static JObject ProblemsJson(CustomEnvironments.Core.Problems problems) => new JObject
    {
        ["errors"] = new JArray(problems.All.Where(p => p.Severity == CustomEnvironments.Core.Severity.Error).Select(p => p.ToString())),
        ["warnings"] = new JArray(problems.All.Where(p => p.Severity == CustomEnvironments.Core.Severity.Warning).Select(p => p.ToString())),
    };
}
