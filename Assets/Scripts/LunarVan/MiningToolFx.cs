using UnityEngine; // MonoBehaviour, LineRenderer, ParticleSystem, AudioSource.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Визуальные и звуковые эффекты ручного инструмента добычи (v0.23): лазерный луч (LineRenderer) от резака
    /// до точки попадания (Raycast), искры в точке контакта (Particle System) и звук работы через группу SFX микшера.
    /// </summary>
    public class MiningToolFx : MonoBehaviour
    {
        public LineRenderer Beam { get; private set; } // Луч резака.
        public ParticleSystem Sparks { get; private set; } // Искры в точке попадания.
        public AudioSource ToolAudio { get; private set; } // Непрерывный звук резака (SFX-группа).
        public int SparksEmitted { get; private set; } // Счётчик выпущенных искр.
        public const float SparkStartSize = 0.02f; // v0.82: фиксированный Start Size искр 0.02 м (мягкие круглые точки, не квадраты).
        public bool BeamVisible => Beam != null && Beam.enabled; // Виден ли луч сейчас.

        float _beamTimer; // Сколько ещё держать луч (для теста/одиночного выстрела).
        static Material _beamMat, _sparkMat; // Общие материалы.

        public void Initialize(PlayerRig player, Camera cam)
        {
            // --- Луч резака ---
            GameObject beamGo = new GameObject("MiningLaserBeam"); // Объект луча.
            beamGo.transform.SetParent(transform, false); beamGo.layer = 0; // Дочерний игроку.
            Beam = beamGo.AddComponent<LineRenderer>(); // Компонент.
            Beam.positionCount = 2; Beam.useWorldSpace = true; Beam.alignment = LineAlignment.View; Beam.textureMode = LineTextureMode.Stretch; // Прямая линия в мире.
            Beam.startWidth = 0.045f; Beam.endWidth = 0.025f; Beam.numCapVertices = 2; Beam.numCornerVertices = 2; // Толщина.
            Beam.sharedMaterial = BeamMaterial(); // Материал.
            Beam.startColor = new Color(0.35f, 0.92f, 1f, 0.95f); Beam.endColor = new Color(1f, 0.92f, 0.65f, 0.95f); // Цвет.
            Beam.shadowCastingMode = ShadowCastingMode.Off; Beam.receiveShadows = false; Beam.enabled = false; // Выключен в покое.
            // --- Искры в точке контакта ---
            GameObject fx = new GameObject("MiningSparks"); // Объект частиц.
            fx.transform.SetParent(transform, false); fx.layer = 0; // Дочерний игроку.
            ParticleSystem ps = fx.AddComponent<ParticleSystem>(); // Система.
            ParticleSystem.MainModule main = ps.main; // Параметры.
            main.loop = true; main.playOnAwake = true; main.simulationSpace = ParticleSystemSimulationSpace.World; // Мировые частицы.
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.5f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f); // Жизнь/скорость.
            main.startSize = new ParticleSystem.MinMaxCurve(SparkStartSize); main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.45f, 1f), new Color(0.7f, 0.85f, 1f, 1f)); // v0.82: Start Size = 0.02f, мягкие круглые искры.
            main.gravityModifier = 0.85f; main.maxParticles = 180; // Гравитация/лимит.
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 0f; // Только по Emit.
            ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = false; // Без формы.
            ParticleSystemRenderer pr = fx.GetComponent<ParticleSystemRenderer>(); // Рендерер.
            pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = SparkMaterial(); pr.shadowCastingMode = ShadowCastingMode.Off; pr.receiveShadows = false; // v0.82: материал принудительно с мягкой круглой текстурой искры.
            Sparks = ps; // Сохраняем.
            // --- Звук работы (петля, SFX-группа микшера) ---
            ToolAudio = gameObject.AddComponent<AudioSource>(); // Источник на игроке.
            ToolAudio.playOnAwake = false; ToolAudio.loop = true; ToolAudio.spatialBlend = 0f; ToolAudio.dopplerLevel = 0f; ToolAudio.volume = 0.28f; // 2D от первого лица.
            ToolAudio.clip = Sfx.GetOne(SfxId.MiningLaserLoop); // Реальный клип (Assets/Audio/Mining/mining_laser.wav).
            AudioManager.Route(ToolAudio, AudioChannel.Sfx); // Группа SFX.
        }

        static Material BeamMaterial()
        {
            if (_beamMat != null) return _beamMat; // Кэш.
            Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); if (sh == null) sh = Shader.Find("Standard"); // Шейдер.
            _beamMat = new Material(sh) { name = "MiningBeamMat" }; // Материал.
            if (_beamMat.HasProperty("_Color")) _beamMat.SetColor("_Color", Color.white); // Цвет через вершины LineRenderer.
            return _beamMat; // Готово.
        }

        static Material SparkMaterial()
        {
            if (_sparkMat != null) return _sparkMat; // Кэш.
            _sparkMat = RuntimeKit.SoftSparkMaterial("MiningSparkMat"); // v0.82: принудительно мягкая круглая текстура искры (radial alpha) — без квадратных билбордов.
            if (_sparkMat != null) _sparkMat.enableInstancing = true;
            return _sparkMat; // Готово.
        }

        // Показывает лазерный луч от инструмента до точки попадания Raycast.
        public void ShowBeam(Vector3 from, Vector3 to, Color color)
        {
            if (Beam == null) return; // Нет луча.
            Beam.SetPosition(0, from); Beam.SetPosition(1, to); // Точки.
            Beam.startColor = new Color(color.r, color.g, color.b, 0.95f); Beam.endColor = new Color(1f, 0.93f, 0.7f, 0.95f); // Цвет.
            Beam.enabled = true; _beamTimer = 0.14f; // Держим луч минимум кадр/короткий импульс.
        }

        public void HideBeam()
        {
            _beamTimer = 0f; if (Beam != null) Beam.enabled = false; // Скрыть.
        }

        // Включает/выключает непрерывный звук резака (группа SFX).
        public void SetLaserLoop(bool on, float pitch = 1f)
        {
            if (ToolAudio == null) return; // Нет источника.
            if (on) // Включить.
            {
                ToolAudio.pitch = Mathf.Clamp(pitch, 0.75f, 1.35f); // Тон.
                if (!ToolAudio.isPlaying) ToolAudio.Play(); // Играем.
            }
            else if (ToolAudio.isPlaying) ToolAudio.Stop(); // Стоп.
        }

        // Выпускает искры в точке контакта (Particle System).
        public void EmitSparks(Vector3 worldPoint, int count, Color color)
        {
            if (Sparks == null || count <= 0) return; // Нечего.
            int c = Mathf.Min(count, 24); // Лимит.
            for (int i = 0; i < c; i++) // По частицам.
            {
                Vector3 dir = UnityEngine.Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.8f + 0.15f; dir.Normalize(); // Вверх/в стороны.
                ParticleSystem.EmitParams ep = new ParticleSystem.EmitParams // Параметры.
                {
                    position = worldPoint + dir * 0.03f,
                    velocity = dir * UnityEngine.Random.Range(1.2f, 3.2f),
                    startLifetime = UnityEngine.Random.Range(0.18f, 0.46f),
                    startSize = SparkStartSize, // v0.82: строго 0.02 м для каждой искры (без гигантских квадратов).
                    startColor = Color.Lerp(color, new Color(1f, 0.85f, 0.4f, 1f), UnityEngine.Random.Range(0f, 0.6f))
                };
                Sparks.Emit(ep, 1); SparksEmitted++; // Выпуск/счётчик.
            }
        }

        // Звук удара/попадания (3D, группа SFX): кирка — металлический удар, резак — шипение/искры.
        public void PlayImpact(Vector3 worldPoint, string toolId)
        {
            bool pick = toolId == MiningTools.Pickaxe; // Кирка?
            SfxId id = pick ? SfxId.PickaxeHit : SfxId.MiningLaserImpact; // Звук.
            Sfx.PlaySpatial(id, worldPoint, pick ? 0.8f : 0.55f, pick ? 1f : (toolId == MiningTools.ReinforcedCutter ? 1.18f : 1f), 1.0f, 18f, null, 0.05f); // Пространственный звук.
        }

        void Update()
        {
            if (_beamTimer > 0f) // Таймер удержания луча.
            {
                _beamTimer -= Time.deltaTime; // Тикает.
                if (_beamTimer <= 0f && Beam != null) Beam.enabled = false; // Гаснет.
            }
        }
    }
}
