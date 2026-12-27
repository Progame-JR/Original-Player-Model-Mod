using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace OgPlayerModelMod
{
    [BepInPlugin("com.yourname.ogplayermodelmod", "OgPlayerModelMod", "6.9.2")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static GameObject ogPrefab;
        public static Material matDarkFur;
        public static Material matLightFur;
        public static Material matGorillaTex;

        // Old 2022 status materials, loaded from the ogmodel bundle by asset name.
        // Missing ones simply fall back to tinting the old dark fur.
        public static Material matInfected; // lava monkey  (infection)
        public static Material matIt;       // rock monkey  ("it" in tag)
        public static Material matIce;      // ice monkey   (hunted in hunt, frozen "it" in freeze tag)

        // Old 2022 name tag fonts (two pieces of the same font): the outline piece is drawn behind
        // the fill piece. Built at runtime from the TTF files in the ogmodel bundle.
        public static TMP_FontAsset nameFillFont;    // Utopium-OL          (front)
        public static TMP_FontAsset nameOutlineFont; // Utopium-OL-outline  (behind)

        // Name tag text size, edited in BepInEx/config/com.yourname.ogplayermodelmod.cfg
        // (Name tag > Scale). 1 = original Gorilla Tag size.
        public static ConfigEntry<float> NameScale;
        public const float NameScaleMin = 0.4f;
        public const float NameScaleMax = 2.5f;

        // Body tracking (IOBT) override: when on, no gorilla (local or remote) is driven by
        // upper-body tracking; everyone uses the normal head + hand tracking pose.
        public static ConfigEntry<bool> DisableBodyTracking;

        void Awake()
        {
            Instance = this;
            NameScale = Config.Bind("Name tag", "Scale", 1f,
                new ConfigDescription("Size of the old name tag text (1 = original Gorilla Tag size, 2 = twice as big).", new AcceptableValueRange<float>(NameScaleMin, NameScaleMax)));
            DisableBodyTracking = Config.Bind("Body tracking", "Disable for everyone", true,
                "Stops upper-body tracking (IOBT) from driving any gorilla, local or remote. Everyone is drawn with the normal hand + head tracking pose.");
            new Harmony("com.yourname.ogplayermodelmod").PatchAll();
            StartCoroutine(LoadAssets());
        }

        // Name of the asset bundle compiled into this DLL (see EmbeddedResource in the .csproj).
        private const string BundleResourceName = "OgPlayerModelMod.ogmodel";

        IEnumerator LoadAssets()
        {
            // The ogmodel bundle is embedded in the DLL, so there is nothing to install next to it.
            AssetBundle bundle = null;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(BundleResourceName))
            {
                if (s != null)
                {
                    byte[] data = new byte[s.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int n = s.Read(data, read, data.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    var request = AssetBundle.LoadFromMemoryAsync(data);
                    yield return request;
                    bundle = request.assetBundle;
                }
            }

            // Fallback for a loose ogmodel file dropped next to the DLL (overrides the embedded one).
            if (bundle == null)
            {
                string bundlePath = Path.Combine(Path.GetDirectoryName(Info.Location), "ogmodel");
                if (File.Exists(bundlePath))
                {
                    var request = AssetBundle.LoadFromFileAsync(bundlePath);
                    yield return request;
                    bundle = request.assetBundle;
                }
            }

            if (bundle == null)
            {
                Debug.LogError("[OgPlayerModelMod] Could not load the ogmodel asset bundle (embedded resource '" + BundleResourceName + "' missing and no ogmodel file next to the DLL)");
                yield break;
            }

            ogPrefab = bundle.LoadAsset<GameObject>("OgGorillaPrefab");
            matDarkFur = bundle.LoadAsset<Material>("darkfur");
            matLightFur = bundle.LoadAsset<Material>("lightfur");
            matGorillaTex = bundle.LoadAsset<Material>("gorillatexture");
            // Status materials are rebuilt on the game's own URP/Lit shader (same as the fur
            // materials) instead of being used straight from the bundle - see CreateStatusMaterial.
            matInfected = CreateStatusMaterial(LoadMaterial(bundle, "infected"));
            matIt = CreateStatusMaterial(LoadMaterial(bundle, "It", "it", "IT"));
            matIce = CreateStatusMaterial(LoadMaterial(bundle, "ice", "Ice", "ICE"));

#if DEBUG
            Debug.Log($"[OgPlayerModelMod] Loaded bundle. prefab={ogPrefab != null} darkfur={matDarkFur != null} lightfur={matLightFur != null} gorillatexture={matGorillaTex != null} infected={matInfected != null} It={matIt != null} ice={matIce != null}");
#endif
            if (matInfected == null || matIt == null || matIce == null)
                Debug.LogWarning("[OgPlayerModelMod] ogmodel bundle is missing old status materials - rebuild the bundle in Unity (Assets > Build AssetBundles). Falling back to tinted fur for the missing ones.");

            // Old name tag fonts: two TextMeshPro font assets built from the TTF files in the bundle.
            Font fillTtf = bundle.LoadAsset<Font>("Utopium-OL");
            Font outlineTtf = bundle.LoadAsset<Font>("Utopium-OL-outline");
            if (fillTtf != null && outlineTtf != null)
            {
                try
                {
                    nameFillFont = TMP_FontAsset.CreateFontAsset(fillTtf);
                    nameOutlineFont = TMP_FontAsset.CreateFontAsset(outlineTtf);
                }
                catch (Exception ex)
                {
                    nameFillFont = null;
                    nameOutlineFont = null;
                    Debug.LogError("[OgPlayerModelMod] Could not build the old name tag fonts at runtime: " + ex);
                }
            }
#if DEBUG
            Debug.Log($"[OgPlayerModelMod] Name fonts loaded. ttf fill={fillTtf != null} outline={outlineTtf != null} tmp fill={nameFillFont != null} outline={nameOutlineFont != null}");
#endif
            if (nameFillFont == null || nameOutlineFont == null)
                Debug.LogWarning("[OgPlayerModelMod] ogmodel bundle is missing the old name tag fonts (Utopium-OL / Utopium-OL-outline) - rebuild the bundle in Unity (Assets > Build AssetBundles). Name tags stay in the game's new font.");

            bundle.Unload(false);

            foreach (var rig in FindObjectsByType<VRRig>(FindObjectsSortMode.None))
                Instance.StartCoroutine(WatchRig(rig));
        }

        static Material LoadMaterial(AssetBundle bundle, params string[] names)
        {
            foreach (string n in names)
            {
                Material m = bundle.LoadAsset<Material>(n);
                if (m != null) return m;
            }
            return null;
        }

        // Rebuilds a bundle status material (It / infected / ice) on the game's own URP/Lit shader.
        // Materials used directly from the bundle keep pointing at the bundle's embedded copy of
        // URP/Lit, which only holds the shader variants the bundle was built with - in VR that made
        // them render through one eye only (and It / infected also had GPU instancing off). The look
        // (textures + tiling, colors, floats, keywords) is copied over and instancing is enabled,
        // exactly like the fur materials from CreateOldMaterial, which draw fine in both eyes.
        static Material CreateStatusMaterial(Material source)
        {
            if (source == null) return null;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null)
                return source; // no game shader available - keep the bundle material as-is

            Material mat = new Material(shader);
            mat.name = source.name;
            mat.CopyPropertiesFromMaterial(source);
            mat.enableInstancing = true;

            // Keep the bundle material's shader keywords (_EMISSION, ...) on the rebuilt material.
            string[] keywords = source.shaderKeywords;
            if (keywords != null)
            {
                for (int i = 0; i < keywords.Length; i++)
                {
                    if (!string.IsNullOrEmpty(keywords[i]))
                        mat.EnableKeyword(keywords[i]);
                }
            }
            return mat;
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

        // Builds a fresh per-rig material that looks like the old 2022 material.
        // Uses the game's URP/Lit shader (same as before) and copies the look from
        // the bundle material so nothing from the bundle has to stay alive.
        public static Material CreateOldMaterial(Material template, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null && template != null)
                shader = template.shader;
            if (shader == null)
                return null;

            Material mat = new Material(shader);
            mat.enableInstancing = true;

            Texture tex = template != null ? template.mainTexture : null;
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                mat.mainTexture = tex;
            }

            SetColor(mat, Color.white);
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", template != null && template.HasProperty("_Smoothness") ? template.GetFloat("_Smoothness") : smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            mat.DisableKeyword("_NORMALMAP");
            return mat;
        }

        public static void SetColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        }
    }

    /// <summary>
    /// Keeps the old gorilla mesh on a rig and always renders it with old 2022 materials only:
    ///   normal           -> slot 0 old dark fur (tinted with the player's color), slot 1 old light fur, slot 2 old gorilla texture
    ///   "it" (index 1)   -> old It material (rock monkey) on slot 0 only
    ///   infected (2)     -> old infected material (lava monkey) on slot 0 only
    ///   hunted (3) / freeze-tag "it" (14) -> old ice material (ice monkey) on slot 0 only
    /// Status materials only replace the body slot; chest (slot 1) and face (slot 2) always keep the old
    /// light fur and gorilla texture. The game's own lava / rock / skin materials are never put on the old
    /// mesh: they are made for the new model and break on the old one. If an old status material is
    /// missing from the bundle, that status falls back to a tint on the old dark fur.
    /// </summary>
    public class OgModelEnforcer : MonoBehaviour
    {
        private const int SlotCount = 3;

        // TextMeshPro "Spacing Options > Character" (em units) used on both name layers.
        private const float NameCharacterSpacing = -20f;

        // ----- Reference Gorilla Visual.prefab name tag layout (in the rig's name anchor frame) -----
        // In the prefab the name lives under the body pivot:  rig > body > Name.
        // The live rig's counterpart of that pivot is its name tag anchor (body_AnchorFrontRight_NameTag,
        // the object VRRig.nameTagAnchor toggles), which is where the game itself parents the name
        // text. So the reference values are used as local coordinates under that anchor.
        // Name  : localPosition (0.08208598, 0.23503782, 0.114070915)
        //         localRotation (-0.031575028, 0.9930423, -0.10016066, -0.053271633)
        //         localScale 1
        // White : fill piece, anchored at (0.0079, 0) and z -0.0002 from Name, rect 20 x 5, font size 0.5
        // Black : outline piece, z +0.0002 in front of the fill (kept pure black and drawn first here)
        static readonly Vector3 RefNamePos = new Vector3(0.08208598f, 0.23503782f, 0.114070915f);
        static readonly Quaternion RefNameRot = new Quaternion(-0.031575028f, 0.9930423f, -0.10016066f, -0.053271633f);
        static readonly Vector3 RefFillOffset = new Vector3(0.0079f, 0f, -0.0002f);
        static readonly Vector3 RefOutlineOffset = new Vector3(0f, 0f, 0.0002f); // from the fill
        static readonly Vector2 RefSizeDelta = new Vector2(20f, 5f);
        const float RefFontSize = 0.5f;

        private SkinnedMeshRenderer smr;
        private VRRig rig;
        private Mesh mesh;
        private Material matBody;
        private Material matChest;
        private Material matFace;

        private readonly Material[] desiredMats = new Material[SlotCount];
        private int lastStatusIndex = -1;
        private Color lastAppliedColor = new Color(-1f, -1f, -1f, -1f);

        // Fallback tints on the old dark fur, used ONLY when the matching old status material is
        // missing from the ogmodel bundle. Change these to taste.
        static readonly Color InfectedTint = new Color(1f, 0.35f, 0.08f, 1f); // infected -> hot orange
        static readonly Color ItTint = new Color(0.62f, 0.62f, 0.68f, 1f);    // "it" -> stone gray
        static readonly Color IceTint = new Color(0.72f, 0.9f, 1f, 1f);       // hunted / frozen -> icy blue
        private bool paintBody;
        private bool initialized;

        // Old name tag font (two layered copies of the rig's name text).
        private TextMeshPro nameFill;
        private TextMeshPro nameOutline;
        private Material nameOutlineMat;
        private MeshRenderer nameFillRenderer;
        private MeshRenderer nameOutlineRenderer;
        private string lastNameText;
        private Color lastNameColor = new Color(-1f, -1f, -1f, -1f);
        private bool nameTagReady;
        private Transform nameAnchor; // rig's name tag anchor (reference body pivot equivalent)

        public void Initialize(VRRig r, SkinnedMeshRenderer renderer)
        {
            rig = r;
            smr = renderer;
            if (rig == null || smr == null) return;

            var ogSmr = Plugin.ogPrefab != null ? Plugin.ogPrefab.GetComponentInChildren<SkinnedMeshRenderer>() : null;
            if (ogSmr == null || ogSmr.sharedMesh == null)
            {
                Debug.LogError("[OgPlayerModelMod] OgGorillaPrefab has no skinned mesh");
                return;
            }

            mesh = Instantiate(ogSmr.sharedMesh);
            mesh.name = ogSmr.sharedMesh.name + "_Og";

            matBody = Plugin.CreateOldMaterial(Plugin.matDarkFur, 0.09f);
            matChest = Plugin.CreateOldMaterial(Plugin.matLightFur, 0f);
            matFace = Plugin.CreateOldMaterial(Plugin.matGorillaTex, 0f);
            if (matBody == null || matChest == null || matFace == null)
            {
                Debug.LogError("[OgPlayerModelMod] Could not create old materials (shader missing)");
                return;
            }

            HideOtherFaceRenderers();
            HideGameFace();
            initialized = true;

            // Old materials only. The game's current status (e.g. joining mid-round as infected)
            // decides which old material set the rig starts with.
            lastStatusIndex = GetGameStatusIndex();
            RefreshDesired(lastStatusIndex);
            if (paintBody)
            {
                lastAppliedColor = TintFor(lastStatusIndex, rig.playerColor);
                Plugin.SetColor(matBody, lastAppliedColor);
            }
            ApplyFull();
            SetupNameTag();
        }

        void LateUpdate()
        {
            if (!initialized || smr == null || rig == null) return;

            // The game re-enables its own 3D face whenever it refreshes the body; keep it hidden
            // because the old mesh draws its face through the gorilla texture slot.
            HideGameFace();

            // Keep the rig's name tag in the old two-piece font and in sync with the current name.
            SyncNameTag();

            // 1) Which status index the game is using right now (0 = normal, 1 = "it", 2 = infected,
            //    3 = hunted, 14 = freeze tag "it"/frozen, ...). The game's own material is never applied;
            //    the index only selects which OLD material (or tint fallback) the old mesh gets.
            int statusIndex = GetGameStatusIndex();
            if (statusIndex != lastStatusIndex)
            {
#if DEBUG
                {
                    Material oldMat = OldStatusMaterial(statusIndex);
                    Material[] lookup = rig.materialsToChangeTo;
                    string gameEntry = lookup != null && statusIndex < lookup.Length && lookup[statusIndex] != null ? lookup[statusIndex].name : "<empty>";
                    Debug.Log($"[OgPlayerModelMod] {name}: status index {lastStatusIndex} -> {statusIndex}, using {(oldMat != null ? oldMat.name : "old fur set")} (game slot={gameEntry})");
                }
#endif
                lastStatusIndex = statusIndex;
            }

            RefreshDesired(statusIndex);

            // 2) Put the old mesh + all 3 slots back if the game (or anything else) changed them.
            if (!RendererMatches(desiredMats))
            {
#if DEBUG
                {
                    Material[] cur = smr.sharedMaterials;
                    string names = cur == null ? "null" : string.Join(", ", System.Array.ConvertAll(cur, m => m != null ? m.name : "null"));
                    Debug.Log($"[OgPlayerModelMod] Restoring old materials on {name}: meshChanged={smr.sharedMesh != mesh}, incoming=[{names}] (count {(cur != null ? cur.Length : 0)}), setMatIndex={rig.setMatIndex}");
                }
#endif
                ApplyFull();
            }

            // 3) Normal look: tint the old dark fur with the player's color (or the fallback status tint
            //    if an old status material is missing from the bundle).
            if (paintBody)
            {
                Color wantColor = TintFor(statusIndex, rig.playerColor);
                if (wantColor != lastAppliedColor)
                {
                    lastAppliedColor = wantColor;
                    Plugin.SetColor(matBody, wantColor);
                }
            }
        }

        /// <summary>
        /// Old 2022 material for a game status index, with the same roles the old game had:
        ///   1 = "it"         -> It (rock monkey)
        ///   2 = infected     -> infected (lava monkey)
        ///   3 = hunted       -> ice (ice monkey)
        ///   14 = freeze tag  -> ice (frozen "it")
        /// Returns null for the normal look and for unknown modes (those keep the old fur set).
        /// </summary>
        static Material OldStatusMaterial(int statusIndex)
        {
            switch (statusIndex)
            {
                case 1: return Plugin.matIt;
                case 2: return Plugin.matInfected;
                case 3: return Plugin.matIce;
                case 14: return Plugin.matIce;
                default: return null;
            }
        }

        /// <summary>
        /// Fills desiredMats for the given status. A status material only replaces slot 0 (body);
        /// slot 1 (chest) and slot 2 (face/eyes) always keep the old light fur and gorilla texture,
        /// so the face never turns into lava/rock/ice. Normal look uses the old fur set on all 3 slots.
        /// </summary>
        private void RefreshDesired(int statusIndex)
        {
            Material statusMat = OldStatusMaterial(statusIndex);
            if (statusMat != null)
            {
                desiredMats[0] = statusMat;
                desiredMats[1] = matChest;
                desiredMats[2] = matFace;
                paintBody = false;
            }
            else
            {
                desiredMats[0] = matBody;
                desiredMats[1] = matChest;
                desiredMats[2] = matFace;
                paintBody = true;
            }
        }

        static Color TintFor(int statusIndex, Color playerColor)
        {
            switch (statusIndex)
            {
                case 1: // "it" (fallback when the It material is missing)
                    return ItTint;
                case 2: // infected (fallback when the infected material is missing)
                    return InfectedTint;
                case 3: // hunted
                case 14: // freeze tag
                    return IceTint;
                default:
                    return playerColor;
            }
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (matBody != null) Destroy(matBody);
            if (matChest != null) Destroy(matChest);
            if (matFace != null) Destroy(matFace);
            if (nameOutlineMat != null) Destroy(nameOutlineMat);
            if (nameOutline != null) Destroy(nameOutline.gameObject);
        }

        /// <summary>
        /// Status index the game selected through setMatIndex: 0 = normal player skin, 1 = it/rock,
        /// 2 = infected/lava, 3 = hunted, 14 = freeze tag, and further indices for other modes.
        /// The VRRig field is authoritative. It is read even when materialsToChangeTo has no entry
        /// for that index: the current game leaves some entries (e.g. the "it" slot) empty, and
        /// ChangeMaterialLocal still sets setMatIndex for those. Unknown indices keep the old fur set.
        /// </summary>
        private int GetGameStatusIndex()
        {
            int idx = rig.setMatIndex;
            return idx > 0 ? idx : 0;
        }

        private bool RendererMatches(Material[] want)
        {
            if (smr.sharedMesh != mesh) return false;

            Material[] cur = smr.sharedMaterials;
            if (cur == null || cur.Length != SlotCount) return false;

            for (int i = 0; i < SlotCount; i++)
                if (cur[i] != want[i]) return false;

            return true;
        }

        private void ApplyFull()
        {
            if (smr.sharedMesh != mesh)
            {
                smr.sharedMesh = mesh;
                smr.updateWhenOffscreen = true;
            }

            smr.sharedMaterials = desiredMats;
        }

        /// <summary>
        /// Swaps the rig's name text to the old fill font and adds a clone of it behind, using the
        /// outline font. Both pieces are then placed under the VRRig root at the Reference Gorilla
        /// Visual.prefab pose/size (see PlaceNameTag). The outline material draws a little earlier in
        /// the transparent queue, so the fill always renders on top of it.
        /// </summary>
        private void SetupNameTag()
        {
            if (nameTagReady) return;
            if (rig.playerText1 == null || Plugin.nameFillFont == null || Plugin.nameOutlineFont == null)
                return;

            try
            {
                TextMeshPro src = rig.playerText1;

                // The reference prefab hangs Name under the body pivot; the live equivalent is the
                // rig's name tag anchor (body_AnchorFrontRight_NameTag). Use it, not the VRRig root.
                if (nameAnchor == null)
                {
                    if (rig.nameTagAnchor != null && rig.nameTagAnchor.transform != rig.transform)
                        nameAnchor = rig.nameTagAnchor.transform;
                    else if (src.transform.parent != null && src.transform.parent != rig.transform)
                        nameAnchor = src.transform.parent;
                    else
                        nameAnchor = rig.transform;
                }

                GameObject clone = Instantiate(src.gameObject, src.transform.parent, false);
                clone.name = src.gameObject.name + "_UtopiumOutline";

                // The clone only needs the text component; drop anything else copied from the original.
                foreach (MonoBehaviour mb in clone.GetComponents<MonoBehaviour>())
                    if (!(mb is TMP_Text)) Destroy(mb);

                nameFill = src;
                nameOutline = clone.GetComponent<TextMeshPro>();
                if (nameOutline == null)
                {
                    Destroy(clone);
                    Debug.LogError("[OgPlayerModelMod] Name tag clone has no TextMeshPro component");
                    return;
                }

                nameFill.font = Plugin.nameFillFont;
                nameFill.fontSharedMaterial = Plugin.nameFillFont.material;

                nameOutlineMat = new Material(Plugin.nameOutlineFont.material);
                nameOutlineMat.renderQueue = Mathf.Max(0, nameOutlineMat.renderQueue - 10); // outline first, fill on top
                nameOutline.font = Plugin.nameOutlineFont;
                nameOutline.fontSharedMaterial = nameOutlineMat;
                nameOutline.raycastTarget = false;

                nameFillRenderer = nameFill.GetComponent<MeshRenderer>();
                nameOutlineRenderer = nameOutline.GetComponent<MeshRenderer>();
                if (nameFillRenderer != null)
                {
                    nameFillRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    nameFillRenderer.receiveShadows = false;
                }
                if (nameOutlineRenderer != null)
                {
                    nameOutlineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    nameOutlineRenderer.receiveShadows = false;
                }

                // One-to-one with Reference Gorilla Visual.prefab: same text size and layout on both
                // pieces, and both placed under the rig's name anchor at the reference local pose.
                ApplyReferenceTextStyle(nameFill);
                ApplyReferenceTextStyle(nameOutline);
                PlaceNameTag();

                nameTagReady = true;
                lastNameText = null;
                lastNameColor = new Color(-1f, -1f, -1f, -1f);
                SyncNameTag();

#if DEBUG
                Debug.Log($"[OgPlayerModelMod] {name}: old name tag font applied");
                Debug.Log($"[OgPlayerModelMod] {name}: name anchor '{(nameAnchor != null ? nameAnchor.name : "null")}' localPos={(nameAnchor != null ? nameAnchor.localPosition.ToString("F4") : "-")} localEuler={(nameAnchor != null ? nameAnchor.localEulerAngles.ToString("F2") : "-")} rigLocalPos={(nameAnchor != null && rig.transform != null ? rig.transform.InverseTransformPoint(nameAnchor.position).ToString("F4") : "-")}");
#endif
            }
            catch (Exception ex)
            {
                Debug.LogError("[OgPlayerModelMod] Could not set up old name tag font: " + ex);
            }
        }


        /// <summary>
        /// Text settings copied from Reference Gorilla Visual.prefab (White / Black): rect 20 x 5 with
        /// centre anchors and pivot, font size 0.5, auto-sizing off, horizontal Center, vertical Middle,
        /// character spacing -20, kerning off, wrapping Normal, overflow Overflow, rich text on.
        /// TMP setters ignore values that are already set, so this can run every frame.
        /// </summary>
        private static void ApplyReferenceTextStyle(TextMeshPro text)
        {
            text.enableAutoSizing = false;
            if (text.fontSize != RefFontSize) text.fontSize = RefFontSize;
            if (text.horizontalAlignment != HorizontalAlignmentOptions.Center) text.horizontalAlignment = HorizontalAlignmentOptions.Center;
            if (text.verticalAlignment != VerticalAlignmentOptions.Middle) text.verticalAlignment = VerticalAlignmentOptions.Middle;
            if (text.characterSpacing != NameCharacterSpacing) text.characterSpacing = NameCharacterSpacing;
#pragma warning disable 618 // enableKerning is obsolete in newer TMP but still matches the reference prefab's m_enableKerning: 0
            if (text.enableKerning) text.enableKerning = false;
#pragma warning restore 618
            if (text.textWrappingMode != TextWrappingModes.Normal) text.textWrappingMode = TextWrappingModes.Normal;
            if (text.overflowMode != TextOverflowModes.Overflow) text.overflowMode = TextOverflowModes.Overflow;
            if (!text.richText) text.richText = true;
            if (text.raycastTarget) text.raycastTarget = false;

            RectTransform rt = text.rectTransform;
            Vector2 half = new Vector2(0.5f, 0.5f);
            if (rt.anchorMin != half) rt.anchorMin = half;
            if (rt.anchorMax != half) rt.anchorMax = half;
            if (rt.pivot != half) rt.pivot = half;
            if (rt.sizeDelta != RefSizeDelta) rt.sizeDelta = RefSizeDelta;
        }

        /// <summary>
        /// Places both name pieces under the rig's name tag anchor (the live equivalent of the
        /// reference prefab's body pivot, and where the game itself keeps its name text) at the
        /// reference local pose: localPosition (0.0821, 0.2350, 0.1141), localRotation qname, which
        /// puts the name in front of the gorilla's upper chest like the original game.
        /// Scale is the slider value (1 = reference size). Re-applied whenever the game reparents the
        /// text (VRRigAnchorOverrides.UpdateName does that when cosmetics change).
        /// </summary>
        private void PlaceNameTag()
        {
            Transform anchor = nameAnchor != null ? nameAnchor : rig.transform;
            if (anchor == null || nameFill == null || nameOutline == null) return;

            float scale = Plugin.NameScale != null ? Plugin.NameScale.Value : 1f;
            Vector3 scaleVec = new Vector3(scale, scale, scale);
            Vector3 fillPos = RefNamePos + RefNameRot * RefFillOffset;
            Vector3 outlinePos = fillPos + RefNameRot * RefOutlineOffset;

            Transform fill = nameFill.transform;
            if (fill.parent != anchor) fill.SetParent(anchor, false);
            if (fill.localPosition != fillPos) fill.localPosition = fillPos;
            if (fill.localRotation != RefNameRot) fill.localRotation = RefNameRot;
            if (fill.localScale != scaleVec) fill.localScale = scaleVec;

            Transform outline = nameOutline.transform;
            if (outline.parent != anchor) outline.SetParent(anchor, false);
            if (outline.localPosition != outlinePos) outline.localPosition = outlinePos;
            if (outline.localRotation != RefNameRot) outline.localRotation = RefNameRot;
            if (outline.localScale != scaleVec) outline.localScale = scaleVec;
        }

        /// <summary>
        /// Keeps the two name texts in sync every frame: same string (so a renamed player updates on
        /// both layers), black outline behind the game's name color (white / gold), same visibility. Also puts the old fill font
        /// back on the game's text if the game resets it when refreshing the name, and puts both pieces
        /// back at the reference layout if the game moves or reparents them.
        /// </summary>
        private void SyncNameTag()
        {
            if (!nameTagReady)
            {
                SetupNameTag();
                return;
            }
            if (nameFill == null || nameOutline == null) return;

            // Visibility needs no mirroring: both pieces are parented under the rig's name tag
            // anchor, so the game's SetActive calls on it hide and show them with the rig's name.

            if (nameFill.font != Plugin.nameFillFont)
            {
                nameFill.font = Plugin.nameFillFont;
                nameFill.fontSharedMaterial = Plugin.nameFillFont.material;
            }

            // Reference text style (size, alignment, spacing...) on both layers.
            ApplyReferenceTextStyle(nameFill);
            ApplyReferenceTextStyle(nameOutline);

            // Reference pose / size slider, under the rig's name tag anchor.
            PlaceNameTag();

            string wantText = nameFill.text ?? string.Empty;
            if (wantText != lastNameText)
            {
                lastNameText = wantText;
                nameOutline.text = wantText;
            }

            // The outline piece is always black and only follows the fill's alpha, so it stays
            // black behind white and gold names alike.
            Color wantColor = nameFill.color;
            if (wantColor != lastNameColor)
            {
                lastNameColor = wantColor;
                nameOutline.color = new Color(0f, 0f, 0f, wantColor.a);
            }

            if (nameOutline.enabled != nameFill.enabled)
                nameOutline.enabled = nameFill.enabled;
            if (nameFillRenderer != null && nameOutlineRenderer != null && nameOutlineRenderer.enabled != nameFillRenderer.enabled)
                nameOutlineRenderer.enabled = nameFillRenderer.enabled;
            if (nameOutline.gameObject.activeSelf != nameFill.gameObject.activeSelf)
                nameOutline.gameObject.SetActive(nameFill.gameObject.activeSelf);
        }

        private void HideGameFace()
        {
            if (rig.faceSkin != null && rig.faceSkin.enabled)
                rig.faceSkin.enabled = false;

            if (rig.bodyRenderer != null && rig.bodyRenderer.faceRenderer != null && rig.bodyRenderer.faceRenderer.enabled)
                rig.bodyRenderer.faceRenderer.enabled = false;
        }

        private void HideOtherFaceRenderers()
        {
            foreach (Transform t in rig.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("face") && !n.Contains("eye")) continue;

                var r = t.GetComponent<Renderer>();
                if (r != null && r != smr) r.enabled = false;
            }
        }
    }

    [HarmonyPatch(typeof(VRRig), "Awake")]
    class VRRigPatch
    {
        static void Postfix(VRRig __instance) =>
            Plugin.Instance.StartCoroutine(Plugin.WatchRig(__instance));
    }

    // ---------------------------------------------------------------------------------------------
    // Body tracking (IOBT) off for everyone.
    // Normally the local player's upper-body skeleton drives GorillaIK.SkeletonUpdate(), and the
    // "usingNewIK" network flag makes every other client pose that rig from the body-tracking data.
    // The mod skips both, so every gorilla (local and remote, ours and other players') is drawn with
    // the normal head + hand tracking pose, as if nobody had body tracking.
    // ---------------------------------------------------------------------------------------------
    [HarmonyPatch(typeof(GorillaIK), nameof(GorillaIK.SkeletonUpdate))]
    class GorillaIKSkeletonPatch
    {
        static bool Prefix(GorillaIK __instance)
        {
            if (__instance == null || Plugin.DisableBodyTracking == null || !Plugin.DisableBodyTracking.Value) return true;

            // Do what the game does when IOBT is switched off: deactivate the tracking skeleton, put
            // chest-anchored items back to their normal spot, reset the IK to the default body pose...
            bool skeletonWasActive = __instance.skeleton != null && __instance.skeleton.gameObject.activeSelf;
            if (skeletonWasActive)
            {
                __instance.skeleton.gameObject.SetActive(false);
                VRRigAnchorOverrides overrides = __instance.GetComponentInChildren<VRRigAnchorOverrides>(true);
                if (overrides != null) overrides.EnableChestBodyTracking(false);
            }
            if (skeletonWasActive || __instance.usingUpdatedIK)
                __instance.ResetIKData(); // usingUpdatedIK = false, body back to bodyInitialRot

            return false; // ...and never run the game's body tracking update (even if IOBT is on in the menu)
        }
    }

    [HarmonyPatch(typeof(VRRig), "ShouldUseNewIKMethod")]
    class VRRigNewIKPatch
    {
        // Always false: our rig never sends usingNewIK = true, and remote rigs ignore usingNewIK
        // coming in from other players, so body tracking is never applied to any rig.
        static bool Prefix(ref bool __result)
        {
            if (Plugin.DisableBodyTracking == null || !Plugin.DisableBodyTracking.Value) return true;
            __result = false;
            return false;
        }
    }
}
