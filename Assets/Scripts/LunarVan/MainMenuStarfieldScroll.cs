using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v0.90: очень медленная прокрутка звёздного слоя главного меню по диагонали снизу-слева → вверх-вправо.
    /// Слой — полупрозрачная панель далеко за Луной (глубина 390 м): рельеф/горизонт перекрывают её по глубине,
    /// поэтому звёзды никогда не заходят на лунную поверхность (Terrain) и горы.
    /// Прокрутка выполняется сдвигом UV сетки панели (шейдер Sprites/Default не использует _MainTex_ST).
    /// </summary>
    public class MainMenuStarfieldScroll : MonoBehaviour
    {
        public Vector2 ScrollSpeed = new Vector2(0.30f, 0.28f); // Скорость в метрах мира в секунду по X (вправо) и Y (вверх).
        public Vector2 Tiling = new Vector2(2.75f, 1.55f); // Повтор текстуры по ширине/высоте панели (запечён в UV).
        public Vector2 PanelSize = new Vector2(880f, 495f); // Размер панели в метрах мира.

        Mesh _mesh; // Сетка панели (4 вершины).
        Vector2[] _baseUv; // Исходные UV с учётом тайлинга.
        Vector2[] _uv; // Текущие UV.
        Vector2 _shift; // Накопленный сдвиг UV (отрицательный — звёзды движутся вправо-вверх).

        void Awake() { EnsureInit(); }

        void EnsureInit()
        {
            if (_mesh != null && _baseUv != null && _baseUv.Length > 0) return;
            MeshFilter mf = GetComponent<MeshFilter>();
            _mesh = mf != null ? mf.sharedMesh : null;
            if (_mesh == null) return;
            Vector2[] src = _mesh.uv; if (src == null || src.Length == 0) src = new[] { new Vector2(0f, 0f), new Vector2(Tiling.x, 0f), new Vector2(Tiling.x, Tiling.y), new Vector2(0f, Tiling.y) };
            _baseUv = new Vector2[src.Length]; _uv = new Vector2[src.Length];
            for (int i = 0; i < src.Length; i++) { _baseUv[i] = src[i]; _uv[i] = src[i] + _shift; }
        }

        void Update()
        {
            EnsureInit();
            if (_mesh == null || _baseUv == null || _baseUv.Length == 0) return;
            float dt = Time.unscaledDeltaTime; // Меню не должно замирать при timeScale = 0.
            if (dt <= 0f) return;
            if (dt > 0.25f) dt = 0.25f;
            if (PanelSize.x <= 0.01f || PanelSize.y <= 0.01f) return;
            _shift.x -= (ScrollSpeed.x / PanelSize.x) * Tiling.x * dt;
            _shift.y -= (ScrollSpeed.y / PanelSize.y) * Tiling.y * dt;
            for (int i = 0; i < _uv.Length; i++) _uv[i] = _baseUv[i] + _shift;
            _mesh.uv = _uv;
        }

        /// <summary>Текущее UV-смещение (для отладки/тестов).</summary>
        public Vector2 Offset { get { return _shift; } }
    }
}
