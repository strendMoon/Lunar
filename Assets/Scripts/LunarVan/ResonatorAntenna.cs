using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LunarVan
{
    /// <summary>
    /// v1.25: огромная антенна-резонатор на вершине Горы у финального терминала. В сложенном виде — бутон из шести створок
    /// вокруг кристаллического ядра и телескопической мачты; при запуске створки раскрываются, мачта выдвигается, и из
    /// верхнего кристалла бьёт мощный луч кристаллов вверх (в магнитный купол). Управляется из SummitFinaleCutscene.
    /// </summary>
    public class ResonatorAntenna : MonoBehaviour
    {
        public const float FoldedPetalAngle = -16f; // Створки сложены к мачте.
        public const float OpenPetalAngle = 50f; // Створки раскрыты наружу.
        public const float MastLowerHeight = 6f; // Нижняя неподвижная часть мачты.
        public const float MastUpperHeight = 18f; // Выдвижная часть мачты (в раскрытом виде).
        public Transform[] Petals { get; private set; } // Шесть створок-излучателей.
        public Transform MastTelescope { get; private set; } // Выдвижная часть мачты (масштабируется по Y).
        public Transform Tip { get; private set; } // Верхний кристалл-излучатель (начало луча).
        public Transform Core { get; private set; } // Кристаллическое ядро у основания.
        public Light CoreLight { get; private set; } // Свечение ядра.
        public Light BeamLight { get; private set; } // Импульсная подсветка луча.
        public Renderer BeamCore { get; private set; } // Яркое ядро луча.
        public Renderer BeamGlow { get; private set; } // Аддитивный ореол луча.
        public float CurrentFold { get; private set; } // 0 — сложена, 1 — раскрыта.
        public float CurrentBeam { get; private set; } // 0 — луч выключен, 1 — полная мощность.
        public bool BeamActive => BeamCore != null && BeamCore.gameObject.activeSelf; // Активен ли луч.
        public Vector3 TipWorldPosition => Tip != null ? Tip.position : transform.position + Vector3.up * (MastLowerHeight + MastUpperHeight);
        readonly List<float> _yaws = new List<float>(); // Азимуты створок.
        Material _beamMat, _beamGlowMat; // Материалы луча (собственные экземпляры).

        public static ResonatorAntenna Create(Transform parent, Vector3 pos, Quaternion rot)
        {
            GameObject go = new GameObject("ResonatorAntenna"); // Корень антенны.
            go.transform.SetParent(parent, false); go.transform.position = pos; go.transform.rotation = rot;
            ResonatorAntenna a = go.AddComponent<ResonatorAntenna>(); // Компонент.
            a.Build(); // Геометрия и материалы.
            a.ResetClosed(); // Сложенное состояние.
            return a;
        }

        void Build()
        {
            Material concrete = RuntimeKit.Lit("ResonatorConcrete", new Color(0.42f, 0.43f, 0.47f), 0.05f, 0.32f); // Бетон.
            Material dark = RuntimeKit.Lit("ResonatorDark", new Color(0.09f, 0.10f, 0.14f), 0.5f, 0.4f); // Тёмный металл.
            Material metal = RuntimeKit.Lit("ResonatorMetal", new Color(0.52f, 0.56f, 0.64f), 0.75f, 0.55f); // Металл створок.
            Material crystal = RuntimeKit.Lit("ResonatorCrystal", new Color(0.18f, 0.62f, 0.85f), 0.1f, 0.5f, new Color(1.3f, 3.6f, 5.2f)); // Кристаллические вставки.
            Material core = RuntimeKit.Lit("ResonatorCore", new Color(0.55f, 0.88f, 1f), 0.1f, 0.6f, new Color(2.8f, 5.6f, 7.8f)); // Ядро/верхний кристалл.

            // --- Основание: бетонный пьедестал, тёмная ступень, металлический пояс ---
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Base", transform, new Vector3(0f, 0.5f, 0f), new Vector3(5.0f, 0.5f, 5.0f), concrete, Layers.Prop, false);
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BaseStep", transform, new Vector3(0f, 1.12f, 0f), new Vector3(3.3f, 0.14f, 3.3f), dark, Layers.Prop, false);
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "BaseRing", transform, new Vector3(0f, 1.34f, 0f), new Vector3(3.7f, 0.10f, 3.7f), metal, Layers.Prop, false);
            for (int k = 0; k < 6; k++) // Светящиеся кристаллические метки по кругу основания.
            {
                float a = k * 60f * Mathf.Deg2Rad; RuntimeKit.Primitive(PrimitiveType.Cube, "BaseCrystal" + k, transform, new Vector3(Mathf.Sin(a) * 2.15f, 1.22f, Mathf.Cos(a) * 2.15f), new Vector3(0.35f, 0.35f, 0.35f), crystal, Layers.Prop, false, 0.4f, new Vector3(45f, k * 60f, 0f));
            }
            // --- Мачта: нижняя часть + выдвижной телескоп ---
            Transform mast = RuntimeKit.Child("Mast", transform, new Vector3(0f, 1.4f, 0f)); // Основание мачты.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "MastLower", mast, new Vector3(0f, MastLowerHeight * 0.5f, 0f), new Vector3(0.95f, MastLowerHeight * 0.5f, 0.95f), metal, Layers.Prop, false);
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "MastBand", mast, new Vector3(0f, MastLowerHeight - 0.15f, 0f), new Vector3(1.35f, 0.18f, 1.35f), dark, Layers.Prop, false);
            MastTelescope = RuntimeKit.Child("MastTelescope", mast, new Vector3(0f, MastLowerHeight, 0f)); // Выдвижная секция (масштаб по Y).
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "MastUpper", MastTelescope, new Vector3(0f, MastUpperHeight * 0.5f, 0f), new Vector3(0.62f, MastUpperHeight * 0.5f, 0.62f), metal, Layers.Prop, false);
            for (int k = 0; k < 4; k++) // Кольца жёсткости выдвижной мачты.
            {
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "MastTier" + k, MastTelescope, new Vector3(0f, 2.5f + k * 4.3f, 0f), new Vector3(0.86f, 0.12f, 0.86f), dark, Layers.Prop, false);
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "MastGlow" + k, MastTelescope, new Vector3(0f, 3.4f + k * 4.3f, 0f), new Vector3(0.68f, 0.35f, 0.68f), crystal, Layers.Prop, false);
            }
            Tip = RuntimeKit.Child("Tip", MastTelescope, new Vector3(0f, MastUpperHeight, 0f)); // Верхний излучатель.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "TipCrystal", Tip, Vector3.zero, new Vector3(1.55f, 2.5f, 1.55f), core, Layers.Prop, false);
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "TipCollar", Tip, new Vector3(0f, -0.9f, 0f), new Vector3(1.25f, 0.22f, 1.25f), dark, Layers.Prop, false);
            // --- Кристаллическое ядро на пьедестале ---
            Core = RuntimeKit.Child("Core", transform, new Vector3(0f, 3.3f, 0f));
            RuntimeKit.Primitive(PrimitiveType.Sphere, "CoreCrystal", Core, Vector3.zero, new Vector3(1.7f, 1.7f, 1.7f), core, Layers.Prop, false, 0.5f);
            RuntimeKit.Primitive(PrimitiveType.Cube, "CoreShardA", Core, new Vector3(0.95f, 0.25f, 0f), new Vector3(0.45f, 0.9f, 0.45f), crystal, Layers.Prop, false, 0.4f, new Vector3(0f, 0f, 35f));
            RuntimeKit.Primitive(PrimitiveType.Cube, "CoreShardB", Core, new Vector3(-0.85f, -0.3f, 0.2f), new Vector3(0.4f, 0.8f, 0.4f), crystal, Layers.Prop, false, 0.4f, new Vector3(20f, 25f, -40f));
            GameObject cl = new GameObject("CoreLight"); cl.transform.SetParent(Core, false); CoreLight = cl.AddComponent<Light>(); CoreLight.type = LightType.Point; CoreLight.color = new Color(0.35f, 0.82f, 1f, 1f); CoreLight.intensity = 1.2f; CoreLight.range = 22f; CoreLight.shadows = LightShadows.None;

            // --- Шесть раскрывающихся створок-излучателей вокруг мачты ---
            int petalsCount = 6; Petals = new Transform[petalsCount]; _yaws.Clear();
            for (int k = 0; k < petalsCount; k++)
            {
                float yaw = k * 360f / petalsCount; _yaws.Add(yaw);
                Transform pivot = RuntimeKit.Child("PetalPivot" + k, mast, Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.1f, 1.3f), Quaternion.Euler(FoldedPetalAngle, yaw, 0f));
                RuntimeKit.Primitive(PrimitiveType.Cube, "PetalArm" + k, pivot, new Vector3(0f, 5.4f, 0f), new Vector3(0.42f, 11.0f, 0.82f), metal, Layers.Prop, false, 0.4f);
                RuntimeKit.Primitive(PrimitiveType.Cube, "PetalSpine" + k, pivot, new Vector3(0f, 5.8f, 0.44f), new Vector3(0.18f, 7.6f, 0.12f), crystal, Layers.Prop, false);
                RuntimeKit.Primitive(PrimitiveType.Cube, "PetalEmitter" + k, pivot, new Vector3(0f, 11.15f, 0f), new Vector3(0.78f, 0.78f, 0.78f), crystal, Layers.Prop, false, 0.4f, new Vector3(45f, 45f, 0f));
                // Внутренние кристаллические рёбра створки (к ядру).
                RuntimeKit.Primitive(PrimitiveType.Cube, "PetalRibA" + k, pivot, new Vector3(0f, 2.3f, -0.44f), new Vector3(0.06f, 3.2f, 0.06f), dark, Layers.Prop, false);
                Petals[k] = pivot;
            }

            // --- Луч кристаллов (ядро + аддитивный ореол), изначально выключен ---
            _beamMat = RuntimeKit.Lit("ResonatorBeamCoreMat", new Color(0.6f, 0.95f, 1f), 0.0f, 0.2f, new Color(3.2f, 6.4f, 9.5f));
            _beamGlowMat = MakeAdditive("ResonatorBeamGlowMat", new Color(0.35f, 0.85f, 1f, 0.34f), 3110);
            GameObject bc = RuntimeKit.Primitive(PrimitiveType.Cylinder, "ResonatorBeamCore", transform, Vector3.zero, new Vector3(2f, 1f, 2f), _beamMat, Layers.Prop, false); BeamCore = bc.GetComponent<Renderer>(); if (BeamCore != null) { BeamCore.shadowCastingMode = ShadowCastingMode.Off; BeamCore.receiveShadows = false; }
            GameObject bg = RuntimeKit.Primitive(PrimitiveType.Cylinder, "ResonatorBeamGlow", transform, Vector3.zero, new Vector3(6f, 1f, 6f), _beamGlowMat, Layers.Prop, false); BeamGlow = bg.GetComponent<Renderer>(); if (BeamGlow != null) { BeamGlow.shadowCastingMode = ShadowCastingMode.Off; BeamGlow.receiveShadows = false; }
            bc.SetActive(false); bg.SetActive(false);
            GameObject bl = new GameObject("BeamLight"); bl.transform.SetParent(transform, false); BeamLight = bl.AddComponent<Light>(); BeamLight.type = LightType.Point; BeamLight.color = new Color(0.45f, 0.88f, 1f, 1f); BeamLight.intensity = 0f; BeamLight.range = 160f; BeamLight.shadows = LightShadows.None;
        }

        // Аддитивный прозрачный материал для ореола луча (URP Particles/Unlit или Sprites/Default).
        public static Material MakeAdditive(string name, Color color, int queue = 3100)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit"); if (sh == null) sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material m = new Material(sh) { name = name };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", Texture2D.whiteTexture);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = queue;
            return m;
        }

        public void ResetClosed() { Tick(0f, 0f, transform.position + Vector3.up * 600f, 0f); }

        // Анимация антенны: fold01 — раскрытие створок/мачты, beam01 — мощность луча (луч идёт от Tip к beamTopWorld).
        public void Tick(float fold01, float beam01, Vector3 beamTopWorld, float time)
        {
            fold01 = Mathf.Clamp01(fold01); beam01 = Mathf.Clamp01(beam01); CurrentFold = fold01; CurrentBeam = beam01;
            float fs = fold01 * fold01 * (3f - 2f * fold01); // Плавное раскрытие.
            float ang = Mathf.Lerp(FoldedPetalAngle, OpenPetalAngle, fs);
            if (Petals != null) for (int k = 0; k < Petals.Length; k++) if (Petals[k] != null) Petals[k].localRotation = Quaternion.Euler(ang, _yaws[k], 0f);
            if (MastTelescope != null) { float sy = Mathf.Lerp(0.10f, 1f, fs); MastTelescope.localScale = new Vector3(1f, sy, 1f); }
            if (Core != null) { float cs = Mathf.Lerp(0.72f, 1.28f, fs) * (1f + 0.09f * Mathf.Sin(time * 7f) * (0.25f + 0.75f * beam01)); float sh = Mathf.Lerp(0.30f, Mathf.Lerp(1f, 0.92f, beam01), fs); Core.localScale = new Vector3(cs, sh, cs); }
            if (CoreLight != null) CoreLight.intensity = Mathf.Lerp(1.0f, 5.5f, fs) + beam01 * 7f + 0.8f * Mathf.Sin(time * 9f) * beam01;
            bool on = beam01 > 0.001f;
            if (BeamCore != null && BeamCore.gameObject.activeSelf != on) BeamCore.gameObject.SetActive(on);
            if (BeamGlow != null && BeamGlow.gameObject.activeSelf != on) BeamGlow.gameObject.SetActive(on);
            if (on)
            {
                Vector3 tip = TipWorldPosition; Vector3 up = Vector3.up; float full = Mathf.Max(1f, Vector3.Dot(beamTopWorld - tip, up));
                float ext = Mathf.Clamp01(beam01 * 2.4f); float L = full * (ext * ext * (3f - 2f * ext)); // Луч выстреливает вверх за доли секунды.
                float pulse = 1f + 0.07f * Mathf.Sin(time * 24f) + 0.04f * Mathf.Sin(time * 57f);
                float dia = Mathf.Lerp(0.9f, 2.1f, beam01) * pulse; Vector3 mid = tip + up * (L * 0.5f);
                if (BeamCore != null) { BeamCore.transform.position = mid; BeamCore.transform.rotation = Quaternion.identity; BeamCore.transform.localScale = new Vector3(dia, L * 0.5f, dia); }
                if (BeamGlow != null) { BeamGlow.transform.position = mid; BeamGlow.transform.rotation = Quaternion.identity; BeamGlow.transform.localScale = new Vector3(dia * 2.9f, L * 0.5f, dia * 2.9f); }
                if (BeamLight != null) { BeamLight.transform.position = tip + up * 2f; BeamLight.intensity = 9f * beam01; }
            }
            else if (BeamLight != null) BeamLight.intensity = 0f;
        }
    }
}
