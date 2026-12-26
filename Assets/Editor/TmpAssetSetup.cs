using TMPro; // TMP_Settings.
using UnityEditor; // AssetDatabase, SerializedObject, ImportPackage.
using UnityEngine; // Object, Shader.
using UnityEngine.Rendering; // GraphicsSettings.

namespace LunarVan.EditorTools // Редакторные утилиты настройки проекта.
{
    /// <summary>
    /// Готовит ресурсы TextMeshPro для 3D-никнеймов (v0.26): импортирует «TMP Essential Resources» из пакета com.unity.ugui
    /// (шейдеры TMP, TMP Settings, шрифт LiberationSans SDF) и добавляет TMP-шейдеры в Always Included Shaders.
    /// </summary>
    public static class TmpAssetSetup
    {
        public const string ShadersFolder = "Assets/TextMesh Pro/Shaders"; // Куда импортируются шейдеры TMP.

        // Гарантирует наличие TMP Essential Resources и шейдеров для сборки.
        public static void EnsureSettings()
        {
            if (!AssetDatabase.IsValidFolder(ShadersFolder)) // Essential Resources ещё не импортированы.
            {
                string pkg = FindPackagePath(); // Путь к пакету ugui.
                string package = pkg != null ? System.IO.Path.Combine(pkg, "Package Resources", "TMP Essential Resources.unitypackage") : null; // Путь к unitypackage.
                if (!string.IsNullOrEmpty(package) && System.IO.File.Exists(package)) // Файл найден.
                {
                    AssetDatabase.ImportPackage(package, false); // Импортируем TMP Essential Resources (шейдеры, TMP Settings, шрифт).
                    AssetDatabase.Refresh(); // Обновляем базу.
                    Debug.Log("[LunarVan] TMP Essential Resources импортированы из " + package); // Лог.
                }
                else Debug.LogWarning("[LunarVan] TMP Essential Resources не найдены: " + (package ?? "<null>")); // Предупреждение.
            }
            // Если остался наш прежний минимальный TMP Settings в Resources — убираем, чтобы не было двух TMP Settings.
            const string oldSettings = "Assets/Resources/TMP Settings.asset"; // Старый путь.
            if (AssetDatabase.LoadAssetAtPath<Object>(oldSettings) != null && AssetDatabase.LoadAssetAtPath<Object>("Assets/TextMesh Pro/Resources/TMP Settings.asset") != null) AssetDatabase.DeleteAsset(oldSettings); // Удаляем дубликат.
            EnsureAlwaysIncludedShaders(); // Шейдеры TMP в сборку.
            AssetDatabase.SaveAssets(); // Сохраняем изменения.
        }

        // Находит папку пакета com.unity.ugui через сборку TMPro.
        static string FindPackagePath()
        {
            try
            {
                UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMP_Settings).Assembly); // Пакет, которому принадлежит TMPro.
                if (info != null && !string.IsNullOrEmpty(info.resolvedPath)) return info.resolvedPath; // Найден.
            }
            catch { /* игнорируем */ }
            return "Library/PackageCache/com.unity.ugui@9bb0eab91bef"; // Запасной путь кэша.
        }

        // Добавляет TMP-шейдеры в GraphicsSettings → Always Included Shaders (нужно для Shader.Find в Windows-билде).
        static void EnsureAlwaysIncludedShaders()
        {
            string[] names = { "TextMeshPro/Mobile/Distance Field", "TextMeshPro/Distance Field", "TextMeshPro/Sprite", "LunarVan/HorizonHaze" }; // Шейдеры TMP и дымки горизонта.
            Object gs = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset"); // Ассет настроек графики.
            if (gs == null) return; // Нет доступа — пропускаем.
            SerializedObject so = new SerializedObject(gs); // Сериализованное представление.
            SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders"); // Список всегда включаемых шейдеров.
            if (list == null || !list.isArray) return; // Нестандартный формат.
            bool changed = false; // Были ли изменения.
            for (int n = 0; n < names.Length; n++) // По шейдерам.
            {
                Shader sh = Shader.Find(names[n]); // Ищем шейдер TMP.
                if (sh == null) continue; // Нет такого шейдера.
                bool exists = false; // Уже в списке?
                for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) { exists = true; break; } // Поиск.
                if (exists) continue; // Уже включён.
                list.InsertArrayElementAtIndex(list.arraySize); // Добавляем в конец.
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh; // Ссылка на шейдер.
                changed = true; // Изменено.
            }
            if (changed) { so.ApplyModifiedPropertiesWithoutUndo(); Debug.Log("[LunarVan] TMP-шейдеры добавлены в Always Included Shaders"); } // Сохраняем.
        }
    }
}
