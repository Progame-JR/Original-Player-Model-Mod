using BepInEx;
using HarmonyLib;
using UnityEngine;
using System.Collections;
using System.IO;

namespace OgPlayerModelMod
{
    [BepInPlugin("com.yourname.ogplayermodelmod", "OgPlayerModelMod", "6.2.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static GameObject ogPrefab;
        public static Material matDarkFur;
        public static Material matLightFur;
        public static Material matGorillaTex;

        public const bool DebugLogging = true; // turn on for this test

        void Awake()
        {
            Instance = this;
            new Harmony("com.yourname.ogplayermodelmod").PatchAll();
            StartCoroutine(LoadAssets());
        }

        IEnumerator LoadAssets()
        {
            string bundlePath = Path.Combine(Path.GetDirectoryName(Info.Location), "ogmodel");
            var request = AssetBundle.LoadFromFileAsync(bundlePath);
            yield return request;

            var bundle = request.assetBundle;
            if (bundle == null) yield break;

            ogPrefab = bundle.LoadAsset<GameObject>("OgGorillaPrefab");
            matDarkFur = bundle.LoadAsset<Material>("darkfur");
            matLightFur = bundle.LoadAsset<Material>("lightfur");
            matGorillaTex = bundle.LoadAsset<Material>("gorillatexture");

            bundle.Unload(false);

            foreach (var rig in FindObjectsByType<VRRig>(FindObjectsSortMode.None))
                Instance.StartCoroutine(WatchRig(rig));
        }

        public static IEnumerator WatchRig(VRRig rig)
        {
            if (rig == null || ogPrefab == null) yield break;
            if (rig.GetComponent<OgModelEnforcer>() != null) yield break;

            SkinnedMeshRenderer smr = null;
            float timeout = 5f;
            while (timeout > 0f)
            {
                smr = rig.mainSkin != null ? rig.mainSkin : rig.GetComponentInChildren<SkinnedMeshRenderer>();
                if (smr != null) break;
                timeout -= Time.deltaTime;
                yield return null;
            }
            if (smr == null) yield break;

            rig.gameObject.AddComponent<OgModelEnforcer>().Initialize(rig, smr);
        }

        public struct SkinResult
        {
            public Mesh mesh;
            public Material[] mats;
        }

        public static SkinResult ApplySkin(SkinnedMeshRenderer gameSmr)
        {
            var ogSmr = ogPrefab.GetComponentInChildren<SkinnedMeshRenderer>();
            if (gameSmr == null || ogSmr == null) return default;

            Mesh mesh = Instantiate(ogSmr.sharedMesh);
            gameSmr.sharedMesh = mesh;
            gameSmr.updateWhenOffscreen = true;

            int slotCount = mesh.subMeshCount;
            Material[] mats = new Material[slotCount];
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");

            Texture darkTex = matDarkFur ? matDarkFur.mainTexture : null;
            Texture lightTex = matLightFur ? matLightFur.mainTexture : null;
            Texture gorillaTex = matGorillaTex ? matGorillaTex.mainTexture : null;

            for (int i = 0; i < slotCount; i++)
            {
                mats[i] = new Material(lit);
                mats[i].enableInstancing = true;

                Texture tex = i == 0 ? darkTex : (i == 1 ? lightTex : (i == 2 ? gorillaTex : null));
                if (tex != null)
                {
                    mats[i].mainTexture = tex;
                    if (mats[i].HasProperty("_BaseMap"))
                        mats[i].SetTexture("_BaseMap", tex);
                }

                mats[i].SetFloat("_Smoothness", (i == 0) ? 0.09f : 0f);
                mats[i].SetFloat("_Metallic", 0f);
                mats[i].DisableKeyword("_NORMALMAP");
            }

            if (mats.Length > 0)
                mats[0].SetColor("_BaseColor", Color.white); // enforcer overwrites with real color next tick

            gameSmr.sharedMaterials = mats;

            var rig = gameSmr.GetComponentInParent<VRRig>();
            if (rig != null)
            {
                foreach (Transform t in rig.GetComponentsInChildren<Transform>(true))
                    if (t.name.ToLower().Contains("face") || t.name.ToLower().Contains("eye"))
                        if (t.GetComponent<Renderer>()) t.GetComponent<Renderer>().enabled = false;
            }

            if (DebugLogging)
                Debug.Log($"[OgPlayerModelMod] ApplySkin on {gameSmr.gameObject.name}, mesh={mesh.GetInstanceID()}, mat0={mats[0].GetInstanceID()}");

            return new SkinResult { mesh = mesh, mats = mats };
        }
    }

    public class OgModelEnforcer : MonoBehaviour
    {
        private SkinnedMeshRenderer smr;
        private VRRig rig;
        private Plugin.SkinResult ours;
        private Color lastAppliedColor;
        private float recheckTimer;
        private bool weOwnTheMesh;

        // Keywords checked against the CURRENT material/texture names on the
        // renderer to guess whether the game just swapped in its own
        // infected/lava look. This is a heuristic, not an authoritative flag -
        // if it doesn't trigger correctly, DebugLogging will print the real
        // names so the keyword list can be adjusted.
        static readonly string[] InfectedKeywords = { "infect", "lava", "molten" };

        static bool LooksInfected(SkinnedMeshRenderer smr)
        {
            var mats = smr.sharedMaterials;
            if (mats == null) return false;

            foreach (var m in mats)
            {
                if (m == null) continue;
                string matName = m.name.ToLowerInvariant();
                foreach (var kw in InfectedKeywords)
                    if (matName.Contains(kw)) return true;

                var tex = m.mainTexture;
                if (tex != null)
                {
                    string texName = tex.name.ToLowerInvariant();
                    foreach (var kw in InfectedKeywords)
                        if (texName.Contains(kw)) return true;
                }
            }
            return false;
        }

        public void Initialize(VRRig r, SkinnedMeshRenderer renderer)
        {
            rig = r;
            smr = renderer;
            lastAppliedColor = new Color(-1, -1, -1, -1);

            if (LooksInfected(smr))
            {
                weOwnTheMesh = false;
                if (Plugin.DebugLogging)
                    Debug.Log($"[OgPlayerModelMod] {r.gameObject.name} already infected-looking at init - staying hands off");
                return;
            }

            ours = Plugin.ApplySkin(smr);
            weOwnTheMesh = true;
        }

        void LateUpdate()
        {
            if (smr == null || rig == null) return;

            recheckTimer -= Time.deltaTime;
            if (recheckTimer <= 0f)
            {
                recheckTimer = 0.25f;
                bool infectedLooking = LooksInfected(smr);

                if (infectedLooking)
                {
                    if (weOwnTheMesh)
                    {
                        weOwnTheMesh = false;
                        if (Plugin.DebugLogging)
                            Debug.Log($"[OgPlayerModelMod] Backing off on {gameObject.name} - detected infected-looking material");
                    }
                }
                else
                {
                    bool meshChanged = ours.mesh == null || smr.sharedMesh != ours.mesh;
                    bool matsChanged = ours.mats == null || ours.mats.Length == 0
                        || smr.sharedMaterials.Length == 0 || smr.sharedMaterials[0] != ours.mats[0];

                    if (!weOwnTheMesh || meshChanged || matsChanged)
                    {
                        if (Plugin.DebugLogging)
                        {
                            string names = string.Join(", ", System.Array.ConvertAll(smr.sharedMaterials, m => m ? m.name : "null"));
                            Debug.Log($"[OgPlayerModelMod] Reapplying on {gameObject.name} (wasOwned={weOwnTheMesh}, meshChanged={meshChanged}, matsChanged={matsChanged}), incoming mats were: {names}");
                        }
                        ours = Plugin.ApplySkin(smr);
                        weOwnTheMesh = true;
                        lastAppliedColor = new Color(-1, -1, -1, -1);
                    }
                }
            }

            if (weOwnTheMesh && ours.mats != null && ours.mats.Length > 0 && rig.playerColor != lastAppliedColor)
            {
                ours.mats[0].SetColor("_BaseColor", rig.playerColor);
                lastAppliedColor = rig.playerColor;
            }
        }
    }

    [HarmonyPatch(typeof(VRRig), "Awake")]
    class VRRigPatch
    {
        static void Postfix(VRRig __instance) =>
            Plugin.Instance.StartCoroutine(Plugin.WatchRig(__instance));
    }
}