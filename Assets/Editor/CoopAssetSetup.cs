using System; // Type.
using System.IO; // Directory/File.
using Unity.Netcode; // NetworkObject.
using Unity.Netcode.Components; // NetworkTransform, NetworkAnimator.
using UnityEditor; // AssetDatabase/PrefabUtility.
using UnityEngine; // GameObject.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// Создаёт сетевые префабы кооператива (v0.32): CoopSession и CoopPlayer в Resources/Prototype/Coop.
    /// NGO требует настоящие prefab-ассеты с ненулевым GlobalObjectIdHash — фиксируем стабильные hash в YAML префаба.
    /// </summary>
    public static class CoopAssetSetup
    {
        const string Dir = "Assets/Resources/Prototype/Coop"; // Папка Resources.

        [MenuItem("Lunar Board → Пересобрать сетевые префабы (Coop)")]
        public static void EnsureAssets()
        {
            Directory.CreateDirectory(Dir); // Создаём папку.
            AssetDatabase.Refresh(); // Импортируем новые скрипты.
            EnsurePrefab("CoopSession", typeof(CoopSessionNetwork)); // Сессия.
            EnsurePrefab("CoopPlayer", typeof(CoopPlayerNetwork)); // Игрок.
            EnsureVanPrefab(); // v1.42: сетевой префаб броневика (NetworkObject + ClientNetworkTransform + VanNetworkSync).
            AssetDatabase.SaveAssets(); // Сохраняем.
            AssetDatabase.Refresh(); // Обновляем ассеты.
        }

        // v1.42: минимальный сетевой префаб броневика — корень с NetworkObject/ClientNetworkTransform/VanNetworkSync.
        // Визуал и VanRig собираются на этом корне в рантайме (VanRig.CreateOn), чтобы все игроки получили один NetworkObject сцены.
        static void EnsureVanPrefab()
        {
            const string path = Dir + "/CoopVan.prefab"; // Путь.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) AssetDatabase.DeleteAsset(path); // Пересоздаём.
            GameObject go = new GameObject("CoopVan"); // Временный корень.
            go.AddComponent<NetworkObject>(); // NetworkObject.
            ClientNetworkTransform cnt = go.AddComponent<ClientNetworkTransform>(); // Владелец-водитель/сервер авторитетен, остальные интерполируют.
            cnt.AuthorityMode = NetworkTransform.AuthorityModes.Owner; cnt.Interpolate = true; cnt.InLocalSpace = false;
            go.AddComponent<VanNetworkSync>(); // NetworkVariable кресел/дверей/шторок/света/радио/радара + ServerRpc.
            PrefabUtility.SaveAsPrefabAsset(go, path); // Сохраняем prefab.
            UnityEngine.Object.DestroyImmediate(go); // Убираем временный.
            const uint fixedHash = 0x56414E31u; // "VAN1" — стабильный GlobalObjectIdHash для NGO.
            string[] lines = File.ReadAllLines(path); bool patched = false; // Патчим hash в YAML.
            for (int i = 0; i < lines.Length; i++) if (lines[i].TrimStart().StartsWith("GlobalObjectIdHash:")) { lines[i] = "  GlobalObjectIdHash: " + fixedHash; patched = true; }
            if (patched) File.WriteAllLines(path, lines); // Записываем.
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate); // Импортируем.
            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path); // Проверка.
            bool ok = saved != null && saved.GetComponent<NetworkObject>() != null && saved.GetComponent<ClientNetworkTransform>() != null && saved.GetComponent<VanNetworkSync>() != null; // Компоненты на месте?
            Debug.Log($"[CoopAssetSetup] CoopVan: GlobalObjectIdHash={fixedHash} patched={patched} netComponents={ok}"); // Лог.
            if (!ok) Debug.LogError("[CoopAssetSetup] CoopVan: неполный набор сетевых компонентов (NetworkObject + ClientNetworkTransform + VanNetworkSync)."); // Ошибка.
        }

        static void EnsurePrefab(string name, Type behaviourType)
        {
            string path = Dir + "/" + name + ".prefab"; // Путь.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) AssetDatabase.DeleteAsset(path); // Пересоздаём с актуальными ссылками на скрипты.
            GameObject go = new GameObject(name); // Временный объект.
            go.AddComponent<NetworkObject>(); // NetworkObject.
            int networkBodyRenderers = 0, networkBodyAnimatables = 0;
            if (name == "CoopPlayer") // v1.41: полноценный сетевой префаб игрока с видимым телом скафандра, NetworkTransform и NetworkAnimator.
            {
                ClientNetworkTransform cnt = go.AddComponent<ClientNetworkTransform>(); // Клиент-авторитетная синхронизация позиции/поворота.
                cnt.AuthorityMode = NetworkTransform.AuthorityModes.Owner; cnt.Interpolate = true; cnt.InLocalSpace = false;
                Transform visual = new GameObject("RemoteVisual").transform; visual.SetParent(go.transform, false); // Контейнер визуала (та же структура, что ждёт CoopPlayerNetwork).
                GameObject bodyGo = null;
                // Берём готовое тело CharacterBody из испечённого Player.prefab (все меши/материалы/кости уже сериализованы).
                GameObject playerAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
                GameObject tempPlayer = playerAsset != null ? (GameObject)PrefabUtility.InstantiatePrefab(playerAsset) : null;
                Transform srcBody = tempPlayer != null ? tempPlayer.transform.Find("CharacterBody") : null;
                if (srcBody != null)
                {
                    bodyGo = UnityEngine.Object.Instantiate(srcBody.gameObject, visual, false); bodyGo.name = "NetworkBody";
                    bodyGo.transform.localPosition = Vector3.zero; bodyGo.transform.localRotation = Quaternion.identity; bodyGo.transform.localScale = Vector3.one;
                }
                if (tempPlayer != null) UnityEngine.Object.DestroyImmediate(tempPlayer);
                if (bodyGo == null) bodyGo = PlayerBody.Create(visual, "NetworkBody", false).gameObject; // Запасной вариант, если Player.prefab ещё не испечён.
                // v1.63: удалённое тело (!IsOwner) в префабе сразу полностью видимое — без ShadowsOnly/LocalHeadHidden и выключенных рендереров.
                PlayerBody copiedBody = bodyGo.GetComponent<PlayerBody>();
                if (copiedBody != null) { copiedBody.SetRemoteVisibleOnly(true); copiedBody.SetFirstPerson(false); copiedBody.ForceRemoteVisible(); }
                foreach (Renderer rr in bodyGo.GetComponentsInChildren<Renderer>(true)) { if (rr == null) continue; rr.enabled = true; rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; rr.receiveShadows = true; rr.gameObject.layer = 0; }
                Animator bodyAnimator = bodyGo.GetComponent<Animator>(); if (bodyAnimator == null) bodyAnimator = bodyGo.AddComponent<Animator>();
                if (bodyAnimator.runtimeAnimatorController == null) bodyAnimator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Resources/Prototype/Anim/PlayerLocomotion.controller");
                bodyGo.layer = 0; foreach (Transform t in bodyGo.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
                networkBodyRenderers = bodyGo.GetComponentsInChildren<Renderer>(true).Length; // Проверка: видимый меш скафандра есть в префабе.
                networkBodyAnimatables = bodyGo.GetComponentsInChildren<Animator>(true).Length;
                NetworkAnimator na = go.AddComponent<NetworkAnimator>(); na.Animator = bodyAnimator; na.AuthorityMode = NetworkAnimator.AuthorityModes.Owner; // Синхронизация Animator (Blend Tree/триггеры).
            }
            go.AddComponent(behaviourType); // NetworkBehaviour (файл скрипта назван по классу).
            PrefabUtility.SaveAsPrefabAsset(go, path); // Сохраняем как prefab-ассет.
            UnityEngine.Object.DestroyImmediate(go); // Убираем временный.
            // NGO требует ненулевой стабильный GlobalObjectIdHash в самом prefab-ассете (runtime-generated префабы не поддерживаются).
            uint fixedHash = name == "CoopPlayer" ? 0x504C4159u : 0x434F4F50u; // "PLAY" / "COOP".
            string[] lines = File.ReadAllLines(path); bool patched = false; // Правим YAML префаба.
            for (int i = 0; i < lines.Length; i++) if (lines[i].TrimStart().StartsWith("GlobalObjectIdHash:")) { lines[i] = "  GlobalObjectIdHash: " + fixedHash; patched = true; } // Стабильный hash.
            if (patched) File.WriteAllLines(path, lines); // Записываем.
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate); // Переимпортируем.
            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path); // Проверка.
            bool hasBehaviour = saved != null && saved.GetComponent(behaviourType) != null; // Скрипт привязан?
            bool hasNetComponents = name != "CoopPlayer" || (saved != null && saved.GetComponent<NetworkObject>() != null && saved.GetComponent<ClientNetworkTransform>() != null && saved.GetComponent<NetworkAnimator>() != null && saved.GetComponentInChildren<PlayerBody>(true) != null);
            Debug.Log($"[CoopAssetSetup] {name}: GlobalObjectIdHash={fixedHash} patched={patched} behaviour={hasBehaviour} netComponents={hasNetComponents} bodyRenderers={networkBodyRenderers} animators={networkBodyAnimatables}"); // Лог.
            if (!hasBehaviour) Debug.LogError($"[CoopAssetSetup] Не удалось привязать {behaviourType.Name} к {name}.prefab"); // Ошибка.
            if (!hasNetComponents) Debug.LogError($"[CoopAssetSetup] {name}: неполный набор сетевых компонентов/визуала (NetworkObject + ClientNetworkTransform + NetworkAnimator + PlayerBody)."); // Ошибка.
        }
    }
}
