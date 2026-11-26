using System;
using System.IO;
using System.Linq;
using Path = System.IO.Path;
using TaleWorlds.Engine;
using TaleWorlds.Engine.Screens;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace TpacImporterTest
{
    // Proof that a TpacImporter package works in the game:
    //  1. at the main menu, MetaMesh.GetCopy(name) and its mesh/material/texture links are logged;
    //  2. a small screen renders the prefab in scn_item_tableau and saves a screenshot, then closes itself.
    // Asset name: file 'asset.txt' in the module folder (default tpi_test_crate). Output: proof_log.txt, proof.png.
    public class TestSubModule : MBSubModuleBase
    {
        internal static string Dir; internal static string[] Assets;
        int _frames; bool _pushed;

        internal static void Log(string s) => File.AppendAllText(Path.Combine(Dir, "proof_log.txt"), DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine);

        protected override void OnSubModuleLoad()
        {
            Dir = Path.GetFullPath(Path.Combine(BasePath.Name, "Modules", "TpacImporterTest"));
            var a = Path.Combine(Dir, "asset.txt");
            Assets = File.Exists(a) ? File.ReadAllLines(a).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray() : new[] { "tpi_test_crate" };
            File.WriteAllText(Path.Combine(Dir, "proof_log.txt"), "");
            Log("loaded, assets " + string.Join(", ", Assets));
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            foreach (var asset in Assets)
            try
            {
                var mm = MetaMesh.GetCopy(asset, false, true);
                if (mm == null) { Log($"GetCopy {asset}: NULL (meta mesh not in any loaded package)"); continue; }
                Log($"GetCopy {asset}: OK, meshes={mm.MeshCount}");
                for (int i = 0; i < mm.MeshCount; i++)
                {
                    var m = mm.GetMeshAtIndex(i); var mat = m.GetMaterial();
                    Log($"  mesh {m.Name}: material={mat?.Name} tex0={mat?.GetTexture((Material.MBTextureType)0)?.Name} tex2={mat?.GetTexture((Material.MBTextureType)2)?.Name} tex4={mat?.GetTexture((Material.MBTextureType)4)?.Name}");
                }
                var bb = mm.GetBoundingBox();
                Log($"  bbox min=({bb.min.x:F3},{bb.min.y:F3},{bb.min.z:F3}) max=({bb.max.x:F3},{bb.max.y:F3},{bb.max.z:F3})");
            }
            catch (Exception e) { Log("GetCopy failed: " + e); }
        }

        protected override void OnApplicationTick(float dt)
        {
            if (_pushed || !(ScreenManager.TopScreen is MBInitialScreenBase)) return;
            if (++_frames < 120) return;   // let the main menu settle
            _pushed = true;
            Log("pushing render screen");
            ScreenManager.PushScreen(new ProofScreen());
        }
    }

    public class ProofScreen : ScreenBase
    {
        SceneLayer _layer; Scene _scene; Camera _cam; int _frames; bool _shot;

        protected override void OnInitialize()
        {
            base.OnInitialize();
            _layer = new SceneLayer(true, true);
            AddLayer(_layer);
        }

        protected override void OnActivate()
        {
            base.OnActivate();
            try
            {
                _scene = Scene.CreateNewScene(true, true, DecalAtlasGroup.All, "mono_renderscene");
                _scene.SetName("TpacImporterProof");
                _scene.Read("scn_item_tableau");
                // assets side by side along X, 0.5 m apart
                Vec3 lo = new Vec3(float.MaxValue, float.MaxValue, float.MaxValue), hi = new Vec3(float.MinValue, float.MinValue, float.MinValue);
                float x = 0;
                foreach (var asset in TestSubModule.Assets)
                {
                    var e = GameEntity.Instantiate(_scene, asset, MatrixFrame.Identity);
                    TestSubModule.Log($"prefab {asset} instantiated: {e != null}");
                    if (e == null) continue;
                    var b = e.GetMetaMesh(0)?.GetBoundingBox() ?? new BoundingBox();
                    var shift = new Vec3(x - b.min.x, 0, 0);
                    e.SetGlobalFrame(new MatrixFrame(Mat3.Identity, shift));
                    x += (b.max.x - b.min.x) + 0.5f;
                    lo = Vec3.Vec3Min(lo, b.min + shift); hi = Vec3.Vec3Max(hi, b.max + shift);
                }
                var bb = new BoundingBox { min = lo, max = hi };
                Vec3 c = (bb.min + bb.max) * 0.5f; float r = Math.Max(0.5f, (bb.max - bb.min).Length);
                var lightEnt = GameEntity.CreateEmpty(_scene);
                var light = Light.CreatePointLight(r * 4); light.Intensity = 80; light.LightColor = new Vec3(1, 1, 1);
                lightEnt.AddLight(light); lightEnt.SetGlobalFrame(new MatrixFrame(Mat3.Identity, c + new Vec3(r, -r, r)));
                _cam = Camera.CreateCamera();
                var eye = c + new Vec3(r * 1.1f, -r * 1.1f, r * 0.7f);
                _cam.LookAt(eye, c, new Vec3(0, 0, 1));
                _cam.SetFovVertical((float)Math.PI / 3f, Screen.AspectRatio, 0.05f, 200f);
                _layer.SetScene(_scene);
                _layer.SetCamera(_cam);
                _layer.SceneView.SetSceneUsesShadows(true);
                _layer.SceneView.SetClearGbuffer(true);
                _layer.SetPostfxFromConfig();
                _scene.Tick(0);
            }
            catch (Exception ex) { TestSubModule.Log("render setup failed: " + ex); ScreenManager.PopScreen(); }
        }

        protected override void OnFrameTick(float dt)
        {
            base.OnFrameTick(dt);
            if (_scene == null || !_layer.ReadyToRender()) return;
            _scene.Tick(dt);
            if (Utilities.GetNumberOfShaderCompilationsInProgress() > 0) return;
            _frames++;
            if (_frames == 30 && !_shot) { _shot = true; var p = Path.Combine(TestSubModule.Dir, "proof.png"); Utilities.TakeScreenshot(p); TestSubModule.Log("screenshot " + p); }
            if (_frames == 90) { TestSubModule.Log("done"); ScreenManager.PopScreen(); }
        }

        protected override void OnFinalize()
        {
            _layer?.ClearAll();
            _scene = null;
            base.OnFinalize();
        }
    }
}
