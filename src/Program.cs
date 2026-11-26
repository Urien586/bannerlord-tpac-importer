static class Program
{
    const string Usage = @"TpacImporter 0.1.0 - FBX + textures -> Bannerlord .tpac, without the Modding Kit

  TpacImporter import <model.fbx> [options]
      --name <id>         asset name (default: FBX file name)
      --out <folder>      module folder to write AssetPackages\ and Prefabs\ into (default: <fbx folder>\<name>_tpac)
      --game <folder>     Bannerlord install (default: Steam path); templates are read from Modules\Native
      --diffuse/--normal/--specular <image>   override the textures found in the FBX
      --max-size <px>     largest texture side (default 2048)
      --flip-green        flip normal map green (use for OpenGL-style maps, e.g. Blender bakes)
      --scale <f>         extra uniform scale
  Drag an .fbx onto TpacImporter.exe to import it with the defaults.

  TpacImporter new-module <Modules\Name>    create an empty test module (SubModule.xml)
  TpacImporter roundtrip <in.tpac> <out.tpac>   writer self-test against a game package
  TpacImporter rawinfo <tpac> [filter] | hash-verify <tpac> | extract <src.tpac> <out.tpac> <name...>";

    const string SteamGame = @"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord";

    static int Main(string[] args)
    {
        bool dropped = args.Length == 1 && args[0].EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
        if (dropped) args = new[] { "import", args[0] };
        try
        {
            string Arg(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            switch (args.FirstOrDefault())
            {
                case "import":
                    var o = new Importer.Options
                    {
                        Fbx = Path.GetFullPath(args[1]), Name = Arg("--name"), Game = Arg("--game") ?? SteamGame,
                        Diffuse = Arg("--diffuse"), Normal = Arg("--normal"), Specular = Arg("--specular"), FlipGreen = args.Contains("--flip-green"),
                    };
                    if (Arg("--max-size") is string ms) o.MaxSize = int.Parse(ms);
                    if (Arg("--scale") is string sc) o.Scale = float.Parse(sc, System.Globalization.CultureInfo.InvariantCulture);
                    o.Out = Path.GetFullPath(Arg("--out") ?? Path.Combine(Path.GetDirectoryName(o.Fbx), (o.Name ?? Path.GetFileNameWithoutExtension(o.Fbx)) + "_tpac"));
                    if (IsProtected(o.Out, o.Game)) throw new Exception("refusing to write into an official module");
                    int r = Importer.Run(o);
                    if (dropped) { Console.WriteLine("\nPress a key to close."); Console.ReadKey(); }
                    return r;
                case "new-module": return Module.Create(Path.GetFullPath(args[1]));
                case "roundtrip": return RoundTrip.Run(args[1], args[2]);
                case "rawinfo": return Raw.Info(args[1], args.Length > 2 ? args[2] : null);
                case "hash-verify": return XxHash.Verify(args[1]);
                case "extract": Raw.names_log = true; return Raw.Extract(args[1], args[2], args[3..]);
                default: Console.WriteLine(Usage); return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("error: " + (Environment.GetEnvironmentVariable("TPAC_DEBUG") != null ? e.ToString() : e.Message));
            if (dropped) { Console.WriteLine("\nPress a key to close."); Console.ReadKey(); }
            return 1;
        }
    }

    // official modules ship with <Official value="true"/>
    static bool IsProtected(string outDir, string game)
    {
        var sub = Path.Combine(outDir, "SubModule.xml");
        return File.Exists(sub) && File.ReadAllText(sub).Contains("<Official value=\"true\"", StringComparison.OrdinalIgnoreCase);
    }
}
