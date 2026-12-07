using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Survival2D.Enemies;
using Survival2D.Inventory;
using Survival2D.Player;

namespace Survival2D.NPC
{
    public enum QuestState
    {
        Available,
        Active,
        ReadyToTurnIn,
        Completed
    }

    [Serializable]
    public class QuestEntry
    {
        public string questId;
        public string title;
        public string description;
        public int targetKills;
        public int currentKills;
        public int rewardXp;
        public long rewardZen;
        public QuestState state;
    }

    /// <summary>
    /// Manages open-world quests in Pedra-Clara and displays a compact, non-blocking tracker on the HUD.
    /// </summary>
    public class QuestManager : MonoBehaviour
    {
        public static QuestManager Instance { get; private set; }
        public static event Action OnQuestsChanged;

        private readonly List<QuestEntry> quests = new List<QuestEntry>();
        private Text trackerTitle;
        private Text trackerProgress;
        private Text trackerHint;
        private GameObject trackerRoot;
        private IsometricPlayerController cachedPlayer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<QuestManager>() != null) return;
            var go = new GameObject("ArkonQuestManager");
            DontDestroyOnLoad(go);
            go.AddComponent<QuestManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            InitializeDefaultQuests();
            BuildTrackerUI();
        }

        private void OnEnable()
        {
            IsometricEnemy.OnAnyEnemyKilled += HandleEnemyKilled;
        }

        private void OnDisable()
        {
            IsometricEnemy.OnAnyEnemyKilled -= HandleEnemyKilled;
        }

        private void InitializeDefaultQuests()
        {
            quests.Clear();
            quests.Add(new QuestEntry
            {
                questId = "pedra_clara_tetel_1",
                title = "AmeaÃ§a nos Arredores",
                description = "Derrote 5 Tetel que rondam fora das muralhas de Pedra-Clara.",
                targetKills = 5,
                currentKills = 0,
                rewardXp = 180,
                rewardZen = 150,
                state = QuestState.Available
            });

            quests.Add(new QuestEntry
            {
                questId = "pedra_clara_tetel_2",
                title = "Patrulha da Fronteira",
                description = "Elimine 10 Tetel para abrir a rota comercial atÃ© Valenfort.",
                targetKills = 10,
                currentKills = 0,
                rewardXp = 320,
                rewardZen = 350,
                state = QuestState.Available
            });
        }

        public QuestEntry GetCurrentOfferOrActiveQuest()
        {
            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i].state == QuestState.ReadyToTurnIn || quests[i].state == QuestState.Active)
                    return quests[i];
            }
            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i].state == QuestState.Available)
                    return quests[i];
            }
            return null;
        }

        public void AcceptQuest(string questId)
        {
            var q = quests.Find(x => x.questId == questId);
            if (q == null || q.state != QuestState.Available) return;
            q.state = QuestState.Active;
            q.currentKills = 0;
            RefreshTracker();
            OnQuestsChanged?.Invoke();
        }

        public void TurnInQuest(string questId)
        {
            var q = quests.Find(x => x.questId == questId);
            if (q == null || q.state != QuestState.ReadyToTurnIn) return;

            q.state = QuestState.Completed;
            CharacterStats.Instance?.AddXP(q.rewardXp);
            CurrencyManager.Instance?.AddZen(q.rewardZen);
            RefreshTracker();
            OnQuestsChanged?.Invoke();
        }

        private void HandleEnemyKilled()
        {
            bool changed = false;
            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                if (q.state != QuestState.Active) continue;
                q.currentKills = Mathf.Min(q.targetKills, q.currentKills + 1);
                if (q.currentKills >= q.targetKills)
                {
                    q.state = QuestState.ReadyToTurnIn;
                }
                changed = true;
            }
            if (changed)
            {
                RefreshTracker();
                OnQuestsChanged?.Invoke();
            }
        }

        private void Update()
        {
            if (trackerRoot == null) return;
            bool hide = Survival2D.UI.ArkonLoadingScreen.IsShowing || Survival2D.UI.ArkonCharacterSelectScreen.IsShowing;
            var active = GetActiveOrReadyQuest();
            bool shouldShow = !hide && active != null;
            if (trackerRoot.activeSelf != shouldShow)
            {
                trackerRoot.SetActive(shouldShow);
            }

            if (shouldShow && trackerHint != null)
            {
                if (cachedPlayer == null)
                    cachedPlayer = FindAnyObjectByType<IsometricPlayerController>();

                if (cachedPlayer != null && cachedPlayer.IsAutoMoving)
                {
                    trackerHint.text = "Indo automaticamente... (tecla de direÃ§Ã£o cancela)";
                    trackerHint.color = new Color(0.45f, 1f, 0.72f, 1f);
                }
                else
                {
                    trackerHint.text = active.state == QuestState.ReadyToTurnIn
                        ? "Clique aqui para voltar ao CapitÃ£o Rowan"
                        : "Clique aqui para ir atÃ© o local dos monstros";
                    trackerHint.color = new Color(0.55f, 0.92f, 1f, 1f);
                }
            }
        }

        private QuestEntry GetActiveOrReadyQuest()
        {
            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i].state == QuestState.Active || quests[i].state == QuestState.ReadyToTurnIn)
                    return quests[i];
            }
            return null;
        }

        private void RefreshTracker()
        {
            var q = GetActiveOrReadyQuest();
            if (q == null || trackerTitle == null || trackerProgress == null) return;
            trackerTitle.text = q.title;
            trackerProgress.text = q.state == QuestState.ReadyToTurnIn
                ? "Completa! Volte ao CapitÃ£o Rowan"
                : $"Tetel derrotados: {q.currentKills} / {q.targetKills}";
            trackerProgress.color = q.state == QuestState.ReadyToTurnIn
                ? new Color(0.45f, 1f, 0.55f, 1f)
                : new Color(0.95f, 0.90f, 0.72f, 1f);
        }

        private void BuildTrackerUI()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 410;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            trackerRoot = new GameObject("QuestTracker");
            trackerRoot.transform.SetParent(transform, false);
            var rt = trackerRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-18f, 175f);

            Texture2D frameTex = Resources.Load<Texture2D>("UI/ArkonQuestTrackerBg");
            float width = 390f;
            float height = frameTex != null ? width * ((float)frameTex.height / Mathf.Max(1, frameTex.width)) : 122f;
            height = Mathf.Max(114f, height);
            rt.sizeDelta = new Vector2(width, height);

            Graphic bgGraphic;
            if (frameTex != null)
            {
                var raw = trackerRoot.AddComponent<RawImage>();
                raw.texture = frameTex;
                raw.color = Color.white;
                bgGraphic = raw;
            }
            else
            {
                var bg = trackerRoot.AddComponent<Image>();
                bg.color = new Color(0.06f, 0.06f, 0.09f, 0.85f);
                var outline = trackerRoot.AddComponent<Outline>();
                outline.effectColor = new Color(0.75f, 0.58f, 0.22f, 0.75f);
                outline.effectDistance = new Vector2(1.2f, -1.2f);
                bgGraphic = bg;
            }

            var btn = trackerRoot.AddComponent<Button>();
            btn.targetGraphic = bgGraphic;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.96f, 0.86f, 1f);
            colors.pressedColor = new Color(0.84f, 0.78f, 0.72f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(OnTrackerClicked);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            trackerTitle = CreateLabel("Title", trackerRoot.transform, font, 16, FontStyle.Bold, new Color(1f, 0.86f, 0.36f, 1f), new Vector2(0f, 24f));
            trackerProgress = CreateLabel("Progress", trackerRoot.transform, font, 14, FontStyle.Normal, Color.white, new Vector2(0f, 1f));
            trackerHint = CreateLabel("ClickHint", trackerRoot.transform, font, 12, FontStyle.Bold, new Color(0.55f, 0.92f, 1f, 1f), new Vector2(0f, -22f));
            trackerRoot.SetActive(false);
        }

        private void OnTrackerClicked()
        {
            var q = GetActiveOrReadyQuest();
            if (q == null) return;

            if (cachedPlayer == null)
                cachedPlayer = FindAnyObjectByType<IsometricPlayerController>();
            if (cachedPlayer == null) return;

            if (q.state == QuestState.ReadyToTurnIn)
            {
                var rowan = GameObject.Find("NPC_CapitaoRowan");
                if (rowan != null)
                    cachedPlayer.StartAutoMove(rowan.transform.position, 2.4f);
                return;
            }

            Vector3? initialMonster = FindNearestAliveMonsterPos(cachedPlayer.transform.position);
            if (initialMonster.HasValue)
            {
                cachedPlayer.StartAutoMove(initialMonster.Value, 2.0f, () =>
                {
                    if (cachedPlayer == null) return null;
                    return FindNearestAliveMonsterPos(cachedPlayer.transform.position);
                });
                return;
            }

            var spawner = FindAnyObjectByType<IsometricSpawner>();
            if (spawner != null)
            {
                cachedPlayer.StartAutoMove(spawner.transform.position, 2.5f);
            }
            else
            {
                cachedPlayer.StartAutoMove(new Vector3(0f, cachedPlayer.transform.position.y, 24f), 2.5f);
            }
        }

        private static Vector3? FindNearestAliveMonsterPos(Vector3 fromPos)
        {
            float bestDist = float.MaxValue;
            Vector3? bestPos = null;

            var isoEnemies = FindObjectsByType<IsometricEnemy>(FindObjectsInactive.Exclude);
            for (int i = 0; i < isoEnemies.Length; i++)
            {
                var e = isoEnemies[i];
                if (e == null || !e.gameObject.activeInHierarchy) continue;
                if (e.TryGetComponent<Survival2D.Core.Health>(out var h) && h.CurrentHealth <= 0) continue;
                float d = (e.transform.position - fromPos).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    bestPos = e.transform.position;
                }
            }

            if (bestPos.HasValue) return bestPos;

            var chasers = FindObjectsByType<EnemyChaser>(FindObjectsInactive.Exclude);
            for (int i = 0; i < chasers.Length; i++)
            {
                var e = chasers[i];
                if (e == null || !e.gameObject.activeInHierarchy) continue;
                if (e.TryGetComponent<Survival2D.Core.Health>(out var h) && h.CurrentHealth <= 0) continue;
                float d = (e.transform.position - fromPos).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    bestPos = e.transform.position;
                }
            }

            return bestPos;
        }

        private static Text CreateLabel(string name, Transform parent, Font font, int size, FontStyle style, Color col, Vector2 offset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(28f, 12f);
            rt.offsetMax = new Vector2(-28f, -12f);
            rt.anchoredPosition = offset;

            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }
    }
}
