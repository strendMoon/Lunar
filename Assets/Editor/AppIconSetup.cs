using System.IO; // Directory.
using UnityEditor; // AssetDatabase, TextureImporter, PlayerSettings, MenuItem.
using UnityEditor.Build; // NamedBuildTarget.
using UnityEngine; // Texture2D, Debug, Mathf.

namespace LunarVan.EditorTools
{
    /// <summary>
    /// v1.00: иконка приложения Lunar Board / LunarVan.exe.
    ///  • Assets/Textures/UI/AppIcon.png импортируется без потери качества: Max Size = 1024, Alpha Is Transparency = true,
    ///    Non-Power of 2 = None, Mip Maps = false, сжатие Uncompressed, Compression Quality = 100 (High Quality), RGBA32.
    ///  • PlayerSettings.SetIcons для NamedBuildTarget.Standalone и NamedBuildTarget.Unknown во всех размерах
    ///    (1024, 512, 256, 128, 64, 48, 32, 16) — иконка .exe в проводнике/панели задач Windows и иконка проекта.
    /// </summary>
    public static class AppIconSetup
    {
        public const string IconPath = "Assets/Textures/UI/AppIcon.png"; // Путь иконки в проекте.
        public const int IconMaxSize = 1024; // Максимальный размер (файл уже 1024×1024, не обрезаем и не масштабируем).
        public static readonly int[] ExpectedSizes = { 1024, 512, 256, 128, 64, 48, 32, 16 }; // Все размеры иконки Windows/.

        [MenuItem("Lunar Board/Иконка приложения — AppIcon.png")] // Ручной запуск из меню Unity.
        public static void ApplyMenu() { Apply(); }

        // Основной метод: настройки импорта PNG + назначение иконки во все слоты PlayerSettings.
        public static void Apply()
        {
            AssetDatabase.Refresh(); // Подхватываем файл AppIcon.png.
            if (!File.Exists(IconPath)) { Debug.LogError("[AppIcon] Файл не найден: " + IconPath); return; } // Проверка наличия.
            TextureImporter imp = AssetImporter.GetAtPath(IconPath) as TextureImporter; // Импортер текстуры.
            if (imp == null) { Debug.LogError("[AppIcon] TextureImporter не найден для " + IconPath); return; } // Проверка импортера.

            // --- 1. Импорт без потери качества ---
            imp.textureType = TextureImporterType.Default; // Обычная 2D-текстура (не атлас/спрайт-пак).
            imp.textureShape = TextureImporterShape.Texture2D; // 2D.
            imp.sRGBTexture = true; // Цветная иконка.
            imp.alphaSource = TextureImporterAlphaSource.FromInput; // Альфа берётся из PNG.
            imp.alphaIsTransparency = true; // Прозрачный фон и скруглённые края без ореолов.
            imp.maxTextureSize = IconMaxSize; // Max Size = 1024.
            imp.npotScale = TextureImporterNPOTScale.None; // Non-Power of 2 = None (не менять пропорции/размеры).
            imp.mipmapEnabled = false; // Mip Maps = false (чёткость на всех размерах).
            imp.isReadable = false; // Не нужна CPU-копия в билде.
            imp.wrapMode = TextureWrapMode.Clamp; // Без повторов по краям.
            imp.filterMode = FilterMode.Bilinear; // Гладкое масштабирование иконки в проводнике/панели задач.
            imp.anisoLevel = 1; // Анизотропия не нужна.
            imp.textureCompression = TextureImporterCompression.Uncompressed; // Uncompressed — без потерь и артефактов.
            imp.compressionQuality = 100; // High Quality (100).
            imp.crunchedCompression = false; // Без crunch-сжатия.
            // Платформенный оверрайд для Standalone (Windows .exe): RGBA32 без сжатия, те же параметры.
            TextureImporterPlatformSettings standalone = imp.GetPlatformTextureSettings("Standalone"); // Текущие настройки Standalone.
            standalone.overridden = true; // Явно переопределяем для Standalone.
            standalone.maxTextureSize = IconMaxSize; // 1024.
            standalone.format = TextureImporterFormat.RGBA32; // Несжатый RGBA32 (альфа-канал без потерь).
            standalone.textureCompression = TextureImporterCompression.Uncompressed; // Uncompressed.
            standalone.compressionQuality = 100; // High Quality.
            imp.SetPlatformTextureSettings(standalone); // Применяем оверрайд.
            imp.SaveAndReimport(); // Сохраняем и переимпортируем PNG.

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath); // Загружаем импортированную текстуру.
            if (tex == null) { Debug.LogError("[AppIcon] Не удалось загрузить текстуру после импорта: " + IconPath); return; } // Проверка.
            imp = AssetImporter.GetAtPath(IconPath) as TextureImporter; // Импортер после переимпорта.

            // --- 2. PlayerSettings.SetIcons: Standalone + Unknown, все размеры ---
            NamedBuildTarget[] targets = { NamedBuildTarget.Standalone, NamedBuildTarget.Unknown }; // Цели: Windows Standalone и общая (Unknown/проект).
            for (int t = 0; t < targets.Length; t++)
            {
                NamedBuildTarget target = targets[t]; // Цель.
                int[] sizes = PlayerSettings.GetIconSizes(target, IconKind.Any); // Поддерживаемые размеры для цели.
                if (sizes == null || sizes.Length == 0) { Debug.LogWarning("[AppIcon] Нет слотов иконок для " + target); continue; } // Нет слотов.
                Texture2D[] icons = new Texture2D[sizes.Length]; // Массив иконок в порядке слотов.
                for (int i = 0; i < icons.Length; i++) icons[i] = tex; // Одна и та же квадратная PNG во все размеры (Unity сама масштабирует из 1024×1024).
                PlayerSettings.SetIcons(target, icons, IconKind.Any); // Назначаем иконку во все слоты.
                Debug.Log("[AppIcon] SetIcons " + target.TargetName + ": sizes=[" + string.Join(",", sizes) + "] icons=" + icons.Length); // Лог размеров.
            }
            AssetDatabase.SaveAssets(); // Сохраняем ProjectSettings/импортер.

            // --- 3. Верификация ---
            for (int t = 0; t < targets.Length; t++)
            {
                int[] sizes = PlayerSettings.GetIconSizes(targets[t], IconKind.Any); // Размеры.
                Texture2D[] assigned = PlayerSettings.GetIcons(targets[t], IconKind.Any); // Назначенные иконки.
                bool allAssigned = assigned != null && assigned.Length > 0; // Есть ли иконки.
                if (assigned != null) for (int i = 0; i < assigned.Length; i++) if (assigned[i] != tex) allAssigned = false; // Все слоты — AppIcon.
                Debug.Log("[AppIcon] Verify " + targets[t].TargetName + ": sizes=[" + (sizes != null ? string.Join(",", sizes) : "null") + "] count=" + (assigned != null ? assigned.Length : 0) + " allAppIcon=" + allAssigned); // Лог проверки.
                if (!allAssigned) Debug.LogError("[AppIcon] Не все слоты иконок назначены для " + targets[t]); // Ошибка.
            }
            Debug.Log("[AppIcon] Import: " + tex.width + "x" + tex.height + " format=" + tex.format + " mipmapEnabled=" + imp.mipmapEnabled + " alpha=" + imp.alphaSource + " alphaIsTransparency=" + imp.alphaIsTransparency + " maxSize=" + imp.maxTextureSize + " npot=" + imp.npotScale + " compression=" + imp.textureCompression + " quality=" + imp.compressionQuality + " filter=" + imp.filterMode + " sRGB=" + imp.sRGBTexture); // Итог импорта.
            Debug.Log("[AppIcon] APPLY_OK paths=" + IconPath); // Успех.
        }
    }
}
