// envtool: validate, preview, package and install custom environments with the same code the mod uses.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

static class Program
{
    sealed class Command
    {
        public string Name, Args, Summary, Detail;
        public string[] Aliases = new string[0];
        public Func<Options, int> Run;
    }

    static readonly List<Command> Commands = new List<Command>
    {
        new Command { Name = "new", Args = "<name>", Summary = "create a new environment from a template", Run = Files.New,
            Detail = "Options: --template empty|starter|lit|mirror|lights|neon   --author <name>   --id <id>   --dir <parent folder>   --force\n  Example: envtool new \"Neon Tunnel\" --template mirror" },
        new Command { Name = "templates", Summary = "list the templates for 'new'", Run = Files.TemplateList },
        new Command { Name = "validate", Args = "<folder|file.bsenv|*>...", Summary = "check environments; fails on errors", Aliases = new[] { "check", "lint" }, Run = Inspect.Validate,
            Detail = "Several paths or wildcards are fine. A folder that holds environments is checked entry by entry.\n  Options: --strict (warnings fail too)   --assets <folder>   --json" },
        new Command { Name = "info", Args = "<environment>", Summary = "objects, materials, light channels, cost, features used", Aliases = new[] { "inspect", "stats" }, Run = Inspect.Info },
        new Command { Name = "targets", Args = "<environment>", Summary = "every id and #tag a movement event can target", Run = Inspect.Targets },
        new Command { Name = "preview", Args = "<environment> [out.png]", Summary = "render a picture without starting the game", Aliases = new[] { "render" }, Run = Preview.Run,
            Detail = "Options: --out <png>   --width 1280 --height 720   --fov 70   --camera x,y,z   --look x,y,z   --beat <n>\n  A software approximation: no bloom, mirrors are drawn dark and glossy." },
        new Command { Name = "pack", Args = "<folder> [output.bsenv]", Summary = "validate, then package a folder into a .bsenv", Run = Files.Pack,
            Detail = "Options: --out <file>   --install (also copy into the game)   --no-validate   --assets <folder>" },
        new Command { Name = "unpack", Args = "<file.bsenv> [folder]", Summary = "extract a package so you can edit it", Run = Files.Unpack, Detail = "Options: --out <folder>   --force" },
        new Command { Name = "install", Args = "<folder|file.bsenv>...", Summary = "put environments into the game's CustomEnvironments folder", Run = x => Files.Install(x),
            Detail = "Folders are validated and packed first; an older copy with the same id is replaced.\n  Options: --game <folder>   --dry-run" },
        new Command { Name = "uninstall", Args = "<id|name>", Summary = "remove an installed environment", Aliases = new[] { "remove" }, Run = Files.Uninstall, Detail = "Options: --game <folder>   --dry-run" },
        new Command { Name = "list", Summary = "what is installed in the game, and whether it works", Aliases = new[] { "ls" }, Run = Files.List, Detail = "Options: --game <folder>   --json" },
        new Command { Name = "check-map", Args = "<map folder>", Summary = "check what a map will load for each difficulty", Run = Inspect.CheckMap },
        new Command { Name = "add-to-map", Args = "<map folder> <environment>", Summary = "bundle an environment into a map and write customenvironment.json", Run = Files.AddToMap,
            Detail = "Options: --events <file in the map>   --fallback <installed id>   --force (replace an existing customenvironment.json)" },
        new Command { Name = "watch", Args = "<folder>", Summary = "re-check every time you save; --install keeps the game updated", Run = Tools.Watch },
        new Command { Name = "format", Args = "<folder|file.json>...", Summary = "tidy environment and events JSON", Aliases = new[] { "fmt" }, Run = Inspect.FormatFiles, Detail = "Options: --check (only report)" },
        new Command { Name = "texture", Args = "<kind> [out.png]", Summary = "make a tileable texture: grid, checker, stripes, dots, noise, gradient", Run = Files.Texture,
            Detail = "Options: --size 256   --color #RRGGBB   --color2 #RRGGBB   --seed 1   --out <png>" },
        new Command { Name = "schema", Args = "[folder|file]", Summary = "write the JSON schema for editor completion", Run = Tools.Schema },
        new Command { Name = "doctor", Summary = "find out why something does not work", Run = Tools.Doctor },
        new Command { Name = "config", Args = "[key value]", Summary = "remember your game folder, assets folder, author and strict mode", Run = Tools.Config },
        new Command { Name = "open", Args = "[environments|assets|logs]", Summary = "open a game folder in Explorer", Run = Tools.OpenFolder },
        new Command { Name = "setup", Summary = "make plain 'envtool' work in any terminal (adds it to your user PATH)", Run = Tools.Setup,
            Detail = "Copies envtool to %LOCALAPPDATA%\\CustomEnvironments\\bin and adds that folder to your user PATH. Nothing else is changed.\n  Options: --remove (undo)   --check   --dry-run" },
    };

    const string Global = @"Global options:
  --json        machine-readable output          --quiet, -q   only errors
  --verbose, -v more detail                      --no-color    plain text
  --strict, -s  warnings count as failures       --game <dir>  Beat Saber folder (or BEAT_SABER_DIR, or: envtool config game <dir>)
  --assets <dir> shared assets folder            --version     print the version        --help, -h";

    static int Main(string[] args)
    {
        Options options;
        try { options = Options.Parse(args); }
        catch (UsageException e) { Console.Error.WriteLine("envtool: " + e.Message); Console.Error.WriteLine("Try: envtool --help"); return 2; }
        Out.Setup(options);
        Game.Config = ToolConfig.Load();

        try
        {
            if (options.Flag("version")) { Console.WriteLine("envtool " + Tools.Version); return 0; }
            if (options.Args.Count == 0) { Help(null); return options.Flag("help") ? 0 : 2; }
            var name = options.Args[0].ToLowerInvariant();
            options.Args.RemoveAt(0);
            if (name == "help") { Help(options.Args.FirstOrDefault()); return 0; }
            var command = Commands.FirstOrDefault(c => c.Name == name || c.Aliases.Contains(name));
            if (command == null) { Console.Error.WriteLine("envtool: unknown command '" + name + "'." + Suggest(name)); return 2; }
            if (options.Flag("help")) { Help(command.Name); return 0; }
            return command.Run(options);
        }
        catch (UsageException e)
        {
            Console.Error.WriteLine("envtool: " + e.Message);
            if (e.ShowHelp) Console.Error.WriteLine("Try: envtool help");
            return 2;
        }
        catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is System.IO.InvalidDataException || e is Newtonsoft.Json.JsonException)
        {
            Console.Error.WriteLine("envtool: " + e.Message);
            return 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("envtool: unexpected error: " + e.Message);
            if (options.Flag("verbose")) Console.Error.WriteLine(e);
            return 1;
        }
    }

    static string Suggest(string name)
    {
        var best = Commands.SelectMany(c => new[] { c.Name }.Concat(c.Aliases)).OrderBy(n => Distance(n, name)).First();
        return Distance(best, name) <= 3 ? " Did you mean '" + best + "'?" : " Try: envtool help";
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    static void Help(string topic)
    {
        if (topic != null)
        {
            var c = Commands.FirstOrDefault(x => x.Name == topic || x.Aliases.Contains(topic));
            if (c == null) { Console.WriteLine("No command '" + topic + "'."); return; }
            Console.WriteLine("envtool " + c.Name + (c.Args == null ? "" : " " + c.Args) + "\n  " + c.Summary);
            if (c.Aliases.Length > 0) Console.WriteLine("  Also: " + string.Join(", ", c.Aliases));
            if (c.Detail != null) Console.WriteLine("  " + c.Detail);
            Console.WriteLine("\n" + Global);
            return;
        }
        Console.WriteLine("envtool " + Tools.Version + " - Custom Environments creator tool\n");
        Console.WriteLine("Usage: envtool <command> [options]\n");
        Console.WriteLine(Out.Table(Commands.Select(c => new[] { c.Name + (c.Args == null ? "" : " " + c.Args), c.Summary })));
        Console.WriteLine("\n" + Global);
        Console.WriteLine("\nStart here:   envtool new \"My Environment\"   then   envtool preview my-environment   envtool watch my-environment --install");
        Console.WriteLine("`envtool help <command>` shows details. Run `envtool setup` once so you do not need .\\ in front.");
    }
}
