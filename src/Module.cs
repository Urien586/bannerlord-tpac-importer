using System.Text;

// new-module <Modules\Name>: the smallest SubModule.xml that loads AssetPackages\ and Prefabs\ (no DLL).
static class Module
{
    public static int Create(string dir)
    {
        string id = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
        if (File.Exists(Path.Combine(dir, "SubModule.xml"))) throw new Exception($"{dir} already has a SubModule.xml");
        Directory.CreateDirectory(Path.Combine(dir, "AssetPackages")); Directory.CreateDirectory(Path.Combine(dir, "Prefabs"));
        File.WriteAllText(Path.Combine(dir, "SubModule.xml"), $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Module>
	<Name value=""{id}""/>
	<Id value=""{id}""/>
	<Version value=""v1.0.0""/>
	<DefaultModule value=""false""/>
	<ModuleCategory value=""Singleplayer""/>
	<Official value=""false""/>
	<DependedModules>
		<DependedModule Id=""Native""/>
	</DependedModules>
	<SubModules/>
	<Xmls/>
</Module>
", new UTF8Encoding(false));
        Console.WriteLine($"created {dir}");
        return 0;
    }
}
