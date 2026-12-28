using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Сетевой игрок (отдельный префаб на каждого подключившегося). Владелец отправляет своё состояние (мир или локально в фургоне),
    /// остальные видят удалённую 3D-модель без чужих камер/аудиослушателей: анимации ходьбы, 3D-шаги по поверхностям, экипировка,
    /// предмет в руках и голосовой источник в группе VoiceChat.
    /// </summary>
    public class CoopPlayerNetwork : NetworkBehaviour
    {
        const float SendInterval = 0.05f; // 20 Гц отправка состояния владельцем.
        const float ProfileInterval = 2f; // Редкая пересылка профиля (ник/внешность/одежда) для поздних подключений.

        WorldBootstrap _world; // Мир.
        Transform _visualRoot; // Контейнер удалённой 3D-модели.
        PlayerBody _body; // Тело удалённого игрока.
        HandItemVisualizer _hand; // Предмет в руке (третье лицо).
        bool _seated; // v0.95: удалённый игрок сидит в кресле (Seated в Animator, без Idle/Walk/Run/Jump).
        // v1.15: состояние гибели и ник удалённого напарника (для орбитального наблюдателя и экрана поражения всех игроков).
        public bool RemoteDead { get; private set; } // Удалённый игрок окончательно погиб (по сетевым снимкам).
        public bool HasRemoteState => _hasState; // Получено ли хотя бы одно состояние (координаты/флаги валидны).
        public string RemoteNickname => string.IsNullOrEmpty(_remoteNickname) ? "Напарник" : _remoteNickname; // Ник для плашки наблюдателя.
        string _remoteNickname = "Напарник"; // Ник из профиля удалённого игрока.
        CoopVoiceChat _voice; // Голосовой источник (группа VoiceChat).
        bool _remoteBuilt; // Модель построена.
        bool _hasState; // Получено первое состояние.
        float _sendTimer, _profileTimer, _vaultTimer, _runStatsTimer; // Таймеры владельца (v1.12: + отправка инвентаря/экипировки хосту для save_coop.json; v1.25: + вклад в квоту).
        string _lastSentVault = ""; // Последний отправленный снимок инвентаря (не шлём одинаковый каждый тик).
        bool _vaultAckPending; // v1.12: нужно подтвердить хосту применение восстановленного инвентаря (ack).
        public string LastSentVaultJson => _lastSentVault; // Для тестов/отладки.
        public bool VaultAckPending => _vaultAckPending; // Для тестов/отладки.
        string _lastSentProfile = ""; // Профиль, отправленный владельцем.
        string _pendingProfile = ""; // Профиль, полученный до постройки модели.
        // Цели интерполяции удалённого игрока.
        Vector3 _targetWorldPos; Quaternion _targetWorldRot; Vector3 _targetVanLocalPos; Quaternion _targetVanLocalRot; // Цели.
        float _velX, _velZ, _speed; bool _grounded, _sprint, _remoteDriving; int _equipmentMask = -1; // Анимация/экипировка (+ v1.22: удалённый игрок за рулём).
        int _lastJump = -1, _lastLand = -1, _lastStep = -1, _lastHandUse = -1, _lastHandEquip = -1, _lastHandHoldPose = -1; bool _pendingJump, _pendingLand; // Счётчики (v1.19: + HoldPoseType).
        string _handItem = ""; // Текущий предмет для визуала.
        FixedString64Bytes _handItemFixed; // Последний полученный id.

        public bool IsRemoteVisualBuilt => _remoteBuilt; // Для тестов.
        public PlayerBody RemoteBody => _body; // Для тестов.
        public HandItemVisualizer RemoteHands => _hand; // Для тестов.
        public CoopVoiceChat Voice => _voice; // Для тестов (группа VoiceChat).

        public override void OnNetworkSpawn()
        {
            _world = CoopNetwork.World; // Мир (может быть ещё не загружен на клиенте).
            CoopNetwork.RegisterProxy(this); // В статический список для голоса/тестов.
            if (IsOwner) SetupOwner(); else TryBuildRemote(); // Владелец не показывает свой префаб; остальные видят удалённую модель.
        }

        public override void OnNetworkDespawn()
        {
            CoopNetwork.UnregisterProxy(this); // Убираем из списка.
            if (_voiceCapture != null) _voiceCapture.Shutdown(); // v1.07: отпускаем микрофон при выходе из сети.
            if (_voice != null) _voice.Clear(); // Останавливаем удалённый голосовой поток.
        }

        // Владелец: локальный персонаж уже есть в мире (WorldBootstrap.Player) — сетевой префаб только шлёт его состояние.
        CoopVoiceCapture _voiceCapture; // Локальный захват микрофона владельца.
        public CoopVoiceCapture VoiceCapture => _voiceCapture; // Для тестов.
        void SetupOwner()
        {
            DisableForeignAudioVisual(); // Никаких камер/слушателей/рендереров у локального сетевого префаба.
            _sendTimer = 0f; _profileTimer = 0f; _vaultTimer = 0f; _lastSentVault = ""; _vaultAckPending = false; // Отправка с первого кадра (v1.12: профиль и инвентарь — сразу после готовности мира).
            _voiceCapture = gameObject.AddComponent<CoopVoiceCapture>(); _voiceCapture.Initialize(); // v1.07: захват микрофона строго в кооп-сессии (в одиночной игре компонент не создаётся; PTT/VAD/усиление читаются из настроек).
        }

        // Отключает/удаляет чужие камеры и AudioListener в префабе (требование коопа: каждый управляет только своим персонажем).
        void DisableForeignAudioVisual()
        {
            Camera[] cams = GetComponentsInChildren<Camera>(true); for (int i = 0; i < cams.Length; i++) if (cams[i] != null) cams[i].enabled = false; // Чужие камеры.
            AudioListener[] ls = GetComponentsInChildren<AudioListener>(true); for (int i = 0; i < ls.Length; i++) if (ls[i] != null) ls[i].enabled = false; // Чужие слушатели.
            Renderer[] rs = GetComponentsInChildren<Renderer>(true); for (int i = 0; i < rs.Length; i++) if (rs[i] != null) rs[i].enabled = false; // Прячем возможный визуал префаба.
        }

        public void TryBuildRemote()
        {
            if (IsOwner || _remoteBuilt) return; // Только удалённый и один раз.
            _world = _world != null ? _world : CoopNetwork.World; if (_world == null) return; // Ждём загрузки мира.
            DisableForeignAudioVisual(); // На всякий случай отключаем камеры/слушатели.
            _visualRoot = new GameObject("RemoteVisual").transform; _visualRoot.SetParent(transform, false); // Контейнер модели.
            _body = PlayerBody.Create(_visualRoot, "RemoteBody", false); // Полная 3D-модель персонажа (без камеры/слушателя).
            _body.SetWorld(_world); _body.SetFirstPerson(false); // Вид от третьего лица (голова/шлем видны).
            _body.SetEquipment(true, true, true, true, true); // Стартовая экипировка до первого снимка.
            _hand = HandItemVisualizer.CreateRemote(_body, ""); // Предмет в правой руке (третье лицо).
            _voice = gameObject.AddComponent<CoopVoiceChat>(); _voice.InitializeRemote(); // Голосовой источник в группе VoiceChat.
            _visualRoot.gameObject.SetActive(false); // Покажем после первого состояния.
            _remoteBuilt = true; // Готово.
            if (!string.IsNullOrEmpty(_pendingProfile)) ApplyRemoteProfile(_pendingProfile); // Профиль, пришедший раньше модели.
        }

        // Владелец каждый тик шлёт своё состояние и (редко) профиль.
        void Update()
        {
            if (!IsOwner) { UpdateRemote(); return; } // Удалённые игроки интерполируются/анимируются.
            if (CoopNetwork.World == null || CoopNetwork.World.Player == null) return; // Мир ещё не готов.
            if (NetworkManager == null || !NetworkManager.IsListening) return; // Сеть не активна.
            float udt = Time.unscaledDeltaTime; // Реальное время.
            _sendTimer -= udt; if (_sendTimer <= 0f) { _sendTimer = SendInterval; SubmitStateServerRpc(CaptureLocalState(CoopNetwork.World.Player, CoopNetwork.World)); } // Состояние.
            _runStatsTimer -= udt; // v1.25: раз в секунду отправляем хосту свой вклад (кристаллы/пробы) для итогового окна.
            if (_runStatsTimer <= 0f && CoopNetwork.Session != null)
            {
                _runStatsTimer = 1f; WorldBootstrap rw = CoopNetwork.World;
                if (rw != null && rw.Player != null) { rw.RefreshQuotaCounts(); CoopNetwork.Session.SubmitRunStatsServerRpc(rw.LocalPlayerName, Mathf.Max(rw.RunCollectedCrystals, rw.QuotaCrystalCount), Mathf.Max(rw.RunCollectedSamples, rw.QuotaSampleCount)); }
            }
            _profileTimer -= udt; if (_profileTimer <= 0f) // Профиль (ник, внешность, одежда) — для удалённых моделей.
            {
                _profileTimer = ProfileInterval; string json = JsonUtility.ToJson(CharacterProfile.Current); // JSON профиля.
                if (json != _lastSentProfile) { _lastSentProfile = json; SubmitProfileServerRpc(json); } // Отправляем при изменении/для поздних клиентов.
            }
            // v1.12: снимок инвентаря/экипировки владельца → хосту (для save_coop.json и восстановления при повторном входе).
            _vaultTimer -= udt;
            if (_vaultTimer <= 0f && CoopNetwork.Session != null) // Пора отправить (интервал 1.5 с или сразу после восстановления от хоста).
            {
                _vaultTimer = 1.5f; Inventory inv = CoopNetwork.World.Player.Inventory; // Инвентарь локального игрока.
                if (inv != null)
                {
                    bool ack = _vaultAckPending || CoopNetwork.Session.ConsumeLocalVaultAck(); // Подтверждение применения restore (host ждёт ack, чтобы обновлять ростер).
                    string vj = JsonUtility.ToJson(SaveSystem.CaptureVault(inv, CharacterProfile.Current)); // Профиль (profileId/никнейм) + рюкзак + быстрые слоты + экипировка.
                    if (ack || vj != _lastSentVault) { _lastSentVault = vj; _vaultAckPending = false; CoopNetwork.Session.SubmitVaultServerRpc(vj, ack); } // Шлём при изменении/подтверждении.
                }
            }
        }

        PlayerSyncState CaptureLocalState(PlayerRig p, WorldBootstrap world)
        {
            PlayerSyncState s = new PlayerSyncState(); // Состояние.
            bool inVan = p.Mode != PlayerMode.OnFoot; // В фургоне/за рулём?
            s.flags = (byte)((inVan ? 1 : 0) | (p.IsGrounded ? 2 : 0) | (p.IsSprinting ? 4 : 0) | (p.PassengerSeated ? 8 : 0) | (p.Mode == PlayerMode.Driving ? 16 : 0) | (p.IsDead ? 32 : 0)); // Флаги (v1.15: бит 32 — окончательная гибель).
            s.worldPos = p.transform.position; s.worldRot = p.transform.rotation; // Мир.
            if (inVan && world.Van != null) { s.vanLocalPos = world.Van.transform.InverseTransformPoint(p.transform.position); s.vanLocalRot = Quaternion.Inverse(world.Van.transform.rotation) * p.transform.rotation; } // Локально в фургоне (Parent Space).
            s.velocityX = p.IsSeated ? 0f : (p.Body != null ? p.Body.LastVelocityX : 0f); s.velocityZ = p.IsSeated ? 0f : (p.Body != null ? p.Body.LastVelocityZ : 0f); s.speed = p.IsSeated ? 0f : p.MoveSpeed; // Анимация (v0.95: в кресле скорость 0, только Seated).
            s.jumpCounter = p.JumpCount; s.landCounter = p.LandCount; // Прыжок/приземление.
            s.stepCounter = p.Footsteps != null ? p.Footsteps.StepCount : 0; s.surface = p.Footsteps != null ? (byte)p.Footsteps.LastSurface : (byte)SurfaceType.Regolith; // 3D-шаги.
            s.handUseCounter = p.HandItems != null ? p.HandItems.UseCounter : 0; string item = p.HandItems != null ? p.HandItems.CurrentItemId : ""; // Предмет в руках.
            s.handEquipCounter = p.HandItems != null ? p.HandItems.EquipCounter : 0; // v0.35: счётчик переключения/доставания из-за спины.
            s.handHoldPose = p.HandItems != null ? (byte)p.HandItems.HoldPose : (byte)0; // v1.19: HoldPoseType для синхронизации позы кисти/пальцев.
            FixedString64Bytes fs = default; if (!string.IsNullOrEmpty(item)) { try { fs = new FixedString64Bytes(item); } catch { fs = default; } } s.handItemId = fs; // id предмета.
            int mask = 0; if (p.Inventory != null) for (int i = 0; i < EquipmentRules.SlotCount; i++) if (p.Inventory.EquippedId(i) != null) mask |= 1 << i; // 5 слотов экипировки.
            s.equipmentMask = mask; // Маска.
            return s; // Готово.
        }

        [Rpc(SendTo.Server)] public void SubmitStateServerRpc(PlayerSyncState state)
        {
            if (!IsServer) return; // Только сервер принимает.
            ApplyStateClientRpc(state); // Реле всем (включая хоста); владелец свой эхо-снимок игнорирует.
        }

        [Rpc(SendTo.ClientsAndHost)] public void ApplyStateClientRpc(PlayerSyncState state)
        {
            if (IsOwner) return; // Свой персонаж управляется локально.
            _world = _world != null ? _world : CoopNetwork.World; if (_world == null) return; // Ждём мир.
            if (!_remoteBuilt) TryBuildRemote(); if (!_remoteBuilt) return; // Строим модель.
            ApplyRemoteState(state); // Применяем.
        }

        [Rpc(SendTo.Server)] public void SubmitProfileServerRpc(string json)
        {
            if (!IsServer || string.IsNullOrEmpty(json)) return; // Только сервер.
            if (CoopNetwork.Session != null) CoopNetwork.Session.OnClientProfileReceived(OwnerClientId, json); // v1.12: хост сопоставляет profileId/никнейм с save_coop.json и восстанавливает другу рюкзак/экипировку (или выдаёт стартовый набор).
            ApplyProfileClientRpc(json); // Реле всем (внешность/ник для удалённой модели).
        }

        [Rpc(SendTo.ClientsAndHost)] public void ApplyProfileClientRpc(string json)
        {
            if (IsOwner || string.IsNullOrEmpty(json)) return; // Владельцу свой профиль не нужен.
            if (!_remoteBuilt) { _pendingProfile = json; return; } // Модель ещё не построена — запомним.
            ApplyRemoteProfile(json); // Применяем внешность/ник.
        }

        void ApplyRemoteProfile(string json)
        {
            try // Профиль может быть от старой версии — не падаем.
            {
                CharacterProfile p = JsonUtility.FromJson<CharacterProfile>(json); if (p == null) return; p.Sanitize(); // Разбор.
                _remoteNickname = string.IsNullOrWhiteSpace(p.nickname) ? "Напарник" : p.nickname.Trim(); // v1.15: ник для плашки наблюдателя.
                if (_body != null) _body.ApplyProfile(p, true); // Внешность, одежда и 3D-ник над головой.
            }
            catch { /* Игнорируем повреждённый JSON. */ }
        }

        public void ApplyRemoteState(PlayerSyncState s)
        {
            RemoteDead = s.Dead; // v1.15: запоминаем, жив ли удалённый напарник (мёртвые не выбираются целью наблюдателя).
            bool inVan = s.InVanSpace && _world.Van != null; // Локальные координаты фургона (Parent Space).
            if (inVan) // Привязка к платформе-фургону: позиция/поворот в локальных координатах кузова.
            {
                Transform van = _world.Van.transform; // Трансформ броневика.
                bool entering = transform.parent != van; // Переход с поверхности в салон.
                if (entering) transform.SetParent(van, false); // Привязываем к движущейся платформе (не дёргается при езде).
                _targetVanLocalPos = s.vanLocalPos; _targetVanLocalRot = s.vanLocalRot; // Локальные цели.
                if (entering || !_hasState || (transform.localPosition - _targetVanLocalPos).sqrMagnitude > 25f) { transform.localPosition = _targetVanLocalPos; transform.localRotation = _targetVanLocalRot; } // Вход в салон/первый кадр/телепорт — мгновенно в локальных координатах.
            }
            else // Мировые координаты (вышел из машины на поверхность).
            {
                bool leaving = transform.parent != null; // Переход из салона на поверхность.
                if (leaving) transform.SetParent(null, true); // Отвязываем от фургона.
                _targetWorldPos = s.worldPos; _targetWorldRot = s.worldRot; // Мировые цели.
                if (leaving || !_hasState || (transform.position - _targetWorldPos).sqrMagnitude > 144f) { transform.position = _targetWorldPos; transform.rotation = _targetWorldRot; } // Выход на поверхность/первый кадр/дальний телепорт — мгновенно.
            }
            // Анимация/экипировка/предмет.
            _velX = s.velocityX; _velZ = s.velocityZ; _speed = s.speed; _grounded = s.Grounded; _sprint = s.Sprint; _seated = s.Seated || s.Driving; _remoteDriving = s.Driving; // Параметры Blend Tree + v0.95 Seated (+ v1.22: водитель).
            if (s.equipmentMask != _equipmentMask && _body != null) // 5 слотов экипировки.
            {
                _equipmentMask = s.equipmentMask; // Запоминаем.
                _body.SetEquipment((_equipmentMask & 1) != 0, (_equipmentMask & 2) != 0, (_equipmentMask & 4) != 0, (_equipmentMask & 8) != 0, (_equipmentMask & 16) != 0); // Шлем/куртка/штаны/обувь/рюкзак.
            }
            if (s.handEquipCounter != _lastHandEquip || s.handUseCounter != _lastHandUse || _lastHandHoldPose != s.handHoldPose || !s.handItemId.Equals(_handItemFixed)) // v0.35/v1.19: предмет/анимация с пояса/использование/HoldPoseType.
            {
                _lastHandEquip = s.handEquipCounter; _lastHandUse = s.handUseCounter; _lastHandHoldPose = s.handHoldPose; _handItemFixed = s.handItemId; _handItem = s.handItemId.ToString(); // Запоминаем.
                if (_hand != null) _hand.ApplyNetworkEquip(_handItem, s.handEquipCounter, s.handUseCounter, s.handHoldPose); // Та же анимация с пояса и поза хвата под HoldPoseType (Radmin VPN).
            }
            if (_lastJump < 0) _lastJump = s.jumpCounter; if (_lastLand < 0) _lastLand = s.landCounter; if (_lastStep < 0) _lastStep = s.stepCounter; // Первичная инициализация счётчиков.
            if (s.jumpCounter > _lastJump) { _pendingJump = true; _lastJump = s.jumpCounter; } // Прыжок.
            if (s.landCounter > _lastLand) { _pendingLand = true; _lastLand = s.landCounter; if (_body != null) FootstepSystem.PlayRemoteLanding(_visualRoot != null ? _visualRoot : transform, (SurfaceType)s.surface); } // Приземление + 3D-звук.
            if (s.stepCounter > _lastStep) // Новые шаги — 3D-звук по поверхности.
            {
                int n = Mathf.Min(3, s.stepCounter - _lastStep); _lastStep = s.stepCounter; // Сколько шагов (защита от пачки после лага).
                for (int i = 0; i < n; i++) FootstepSystem.PlayRemoteFootstep(transform, (SurfaceType)s.surface, s.Sprint); // 3D-шаг (spatialBlend=1, группа SFX).
            }
            if (_visualRoot != null) _visualRoot.position = transform.position; // Синхронизация корня визуала.
            if (!_hasState) _hasState = true; // Первое состояние получено.
            if (_visualRoot != null) _visualRoot.gameObject.SetActive(!RemoteDead); // v1.15: тело погибшего напарника скрываем (он не цель наблюдателя).
        }

        // Удалённый игрок: плавная интерполяция в мирском или локальном пространстве фургона + анимация.
        void UpdateRemote()
        {
            if (!_remoteBuilt) { _world = _world != null ? _world : CoopNetwork.World; if (!IsOwner && _world != null) TryBuildRemote(); return; } // Ждём мир.
            if (!_hasState || _world == null) return; // Нет данных.
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (transform.parent != null) // Внутри фургона: локальная интерполяция (кузов движется быстро — прокси едет вместе с ним без дёрганья).
            {
                float k = 1f - Mathf.Exp(-18f * dt); // Плавность.
                transform.localPosition = Vector3.Lerp(transform.localPosition, _targetVanLocalPos, k); transform.localRotation = Quaternion.Slerp(transform.localRotation, _targetVanLocalRot, k); // Локальные координаты.
            }
            else // На поверхности: мировая интерполяция.
            {
                float k = 1f - Mathf.Exp(-16f * dt); // Плавность.
                transform.position = Vector3.Lerp(transform.position, _targetWorldPos, k); transform.rotation = Quaternion.Slerp(transform.rotation, _targetWorldRot, k); // Мировые координаты.
            }
            if (_body != null)
            {
                VanRig van = _world != null ? _world.Van : null; // Фургон мира (для точек хвата на руле).
                if (_remoteDriving && van != null && van.LeftHandGrip != null && van.RightHandGrip != null) // v1.22: напарник за рулём — настоящие руки космонавта держат руль.
                {
                    _body.transform.position = van.transform.TransformPoint(PlayerRig.SeatedBodyRootLocal); // v1.22: сидит на поднятом кресле (+0.14 м).
                    _body.transform.rotation = Quaternion.LookRotation(van.transform.forward, van.transform.up);
                    _body.SetDrivingWheelIK(true, van.LeftHandGrip, van.RightHandGrip); // Two-bone IK к LeftHandGrip/RightHandGrip (видят друзья в коопе).
                    _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, dt, true, 0f);
                }
                else
                {
                    if (_body.WheelIKActive) _body.SetDrivingWheelIK(false, null, null); // Вышел из-за руля — сброс IK.
                    _body.transform.localPosition = _seated ? new Vector3(0f, 0f, -0.40f) : Vector3.zero; // v0.95: как у локального тела — на 0.40 м позади корня камеры.
                    _body.AnimateLocomotion(_seated ? 0f : _velX, _seated ? 0f : _velZ, _seated ? 0f : _speed, _grounded, _sprint, _pendingJump, _pendingLand, dt, _seated, _seated ? 0f : _speed); // Animator: Seated или Idle/Walk/Run/Jump.
                }
                if (_hand != null) _hand.SetVehicleWheelHidden(_remoteDriving); // v1.22: у водителя предмет в руке скрыт (руки на руле).
            }
            _pendingJump = false; _pendingLand = false; // Триггеры одноразовые.
        }
    }
}
