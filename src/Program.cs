using System.Runtime.InteropServices;

static class Program
{
    const string Usage = @"TpacImporter 0.3.1 - FBX + textures -> Bannerlord .tpac, without the Modding Kit

  Run TpacImporter.exe without arguments (or drop an .fbx on it) to open the window.

  TpacImporter import <model.fbx | folder> [options]
      a folder converts every .fbx in it (one .tpac + prefab each, named after the file)
      --name <id>         asset name (default: FBX file name)
      --out <folder>      module folder to write AssetPackages\ and Prefabs\ into (default: <fbx folder>\<name>_tpac)
      --game <folder>     Bannerlord install (default: Steam path); templates are read from Modules\Native
      --diffuse/--normal/--specular <image>   override the textures found in the FBX
      --max-size <px>     largest texture side (default 2048)
      --flip-green        flip normal map green (use for OpenGL-style maps, e.g. Blender bakes)
      --scale <f>         extra uniform scale
      --no-compress       don't merge identical data in the output (merging is lossless and on by default)

  TpacImporter compress <file.tpac | folder> [--out <folder>]
      lossless: data stored more than once in a package is kept once (nothing re-encoded, checked after writing);
      writes copies to <input folder>\compressed\ and never touches the originals
      --strip-edit-data   EXPERIMENTAL, likely crashes: drops mesh edit data, which the game reads when it merges
                          the far LOD of every spawned agent (BatchLastLodMeshes); only for testing

  TpacImporter new-module <Modules\Name>    create an empty test module (SubModule.xml)
  TpacImporter roundtrip <in.tpac> <out.tpac>   writer self-test against a game package
  TpacImporter rawinfo <tpac> [filter] | hash-verify <tpac> | extract <src.tpac> <out.tpac> <name...>";

    public const string SteamGame = @"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord";

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0 || (args.Length == 1 && (args[0].EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) || Directory.Exists(args[0]))))
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm(args.Length == 1 ? Path.GetFullPath(args[0]) : null));
            return 0;
        }
        // WinExe has no console of its own: write into the one that started us (cmd / PowerShell)
        if (AttachConsole(-1))
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
            Console.WriteLine();
        }
        try
        {
            string Arg(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            switch (args.FirstOrDefault())
            {
                case "import":
                    var o = new Importer.Options
                    {
                        Fbx = Path.GetFullPath(args[1]), Name = Arg("--name"), Game = Arg("--game") ?? SteamGame,
                        Diffuse = Arg("--diffuse"), Normal = Arg("--normal"), Specular = Arg("--specular"), FlipGreen = args.Contains("--flip-green"), Compress = !args.Contains("--no-compress"),
                    };
                    if (Arg("--max-size") is string ms) o.MaxSize = int.Parse(ms);
                    if (Arg("--scale") is string sc) o.Scale = float.Parse(sc, System.Globalization.CultureInfo.InvariantCulture);
                    if (Directory.Exists(o.Fbx))
                    {
                        if (o.Name != null || o.Diffuse != null || o.Normal != null || o.Specular != null) throw new Exception("--name and texture overrides are per model; not allowed with a folder");
                        o.Out = Path.GetFullPath(Arg("--out") ?? Path.Combine(o.Fbx, Path.GetFileName(Path.TrimEndingDirectorySeparator(o.Fbx)) + "_tpac"));
                        return Importer.RunBatch(o);
                    }
                    o.Out = Path.GetFullPath(Arg("--out") ?? Path.Combine(Path.GetDirectoryName(o.Fbx), (o.Name ?? Path.GetFileNameWithoutExtension(o.Fbx)) + "_tpac"));
                    return Importer.Run(o);
                case "new-module": return Module.Create(Path.GetFullPath(args[1]));
                case "roundtrip": return RoundTrip.Run(args[1], args[2]);
                case "rawinfo": return Raw.Info(args[1], args.Length > 2 ? args[2] : null);
                case "hash-verify": return XxHash.Verify(args[1]);
                case "analyze": foreach (var f in args[1..]) Compress.Analyze(f); return 0;
                case "compress":
                    {
                        var input = Path.GetFullPath(args[1]);
                        var outDir = Path.GetFullPath(Arg("--out") ?? Path.Combine(Directory.Exists(input) ? input : Path.GetDirectoryName(input), "compressed"));
                        return Compress.RunAll(input, outDir, Console.WriteLine, args.Contains("--strip-edit-data"));
                    }
                case "extract": Raw.names_log = true; return Raw.Extract(args[1], args[2], args[3..]);
                default: Console.WriteLine(Usage); return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("error: " + (Environment.GetEnvironmentVariable("TPAC_DEBUG") != null ? e.ToString() : e.Message));
            return 1;
        }
    }
}
