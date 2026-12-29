using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

[InitializeOnLoad]
internal static class PlayModeTestRunner
{
    private const string Key = "PlayModeTest.State";
    private static readonly List<string> Notes = new List<string>();
    private static readonly List<string> Errors = new List<string>();
    private static Transform _canvas;
    private static SerializedObject _view;
    private static int _step, _frames, _settle;
    private static double _started, _stepStart;
    static PlayModeTestRunner()
    {
        string state = SessionState.GetString(Key, "");
        if (state == "WaitingForCompile")
            EditorApplication.delayCall += () => { SessionState.SetString(Key, "EnteringPlayMode"); EditorApplication.isPlaying = true; };
        else if (state == "EnteringPlayMode")
        {
            Application.logMessageReceived += CaptureError;
            EditorApplication.playModeStateChanged += OnState;
        }
    }
    private static void OnState(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode) return;
        EditorApplication.playModeStateChanged -= OnState;
        SessionState.SetString(Key, "InPlayMode");
        _started = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }
    private static void CaptureError(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception) Errors.Add(message);
    }
    private static GameObject G(string path) => _canvas.Find(path).gameObject;
    private static T Ref<T>(string field) where T : UnityEngine.Object => (T)_view.FindProperty(field).objectReferenceValue;
    private static bool HasUnit(Component slot) => (bool)slot.GetType().GetProperty("HasUnit").GetValue(slot);
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Click(Button b) { Assert(b.isActiveAndEnabled && b.IsInteractable(), "Button unavailable: " + b.name); b.onClick.Invoke(); }
    private static void Shot(string page) { if (page == "Deploy") ScreenCapture.CaptureScreenshot("Assets/T08_Deploy_Final.png"); _settle = 3; }
    private static void Next() { _step++; _stepStart = EditorApplication.timeSinceStartup; }
    private static void Finish(string failure)
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= CaptureError;
        SessionState.SetString("PlayModeTest.Result", string.Join(" | ", Notes) + " | Errors: " + Errors.Count + " " + string.Join("; ",Errors) + (failure == null ? " | PASS" : " | FAIL: " + failure));
        SessionState.SetString(Key,"Done");
        EditorApplication.isPlaying = false;
    }
    private static Rect Bounds(RectTransform t)
    {
        var p = new Vector3[4]; t.GetWorldCorners(p);
        return Rect.MinMaxRect(p[0].x,p[0].y,p[2].x,p[2].y);
    }
    private static void Tick()
    {
        if (++_frames < 4 || _settle-- > 0) return;
        try
        {
            Assert(EditorApplication.timeSinceStartup - _started < 22, "Timed out on step " + _step);
            switch (_step)
            {
                case 0:
                    _canvas = SceneManager.GetActiveScene().GetRootGameObjects().Single(g=>g.name == "MainCanvas").transform;
                    _view = new SerializedObject(_canvas.GetComponent("MainBattleView"));
                    Notes.Add($"Screen={Screen.width}x{Screen.height}; Canvas={((RectTransform)_canvas).rect.size}");
                    Assert(Screen.width == 1920 && Screen.height == 1200, "Game View not 1920×1200");
                    Assert(EventSystem.current && EventSystem.current.currentInputModule, "Missing EventSystem or input module");
                    Assert(!Ref<GameObject>("combatHudRoot").activeSelf, "HUD active on main page");
                    Click(Ref<Button>("stageRulesButton"));
                    Assert(Ref<GameObject>("panelStageRules").activeInHierarchy && Ref<TMP_Text>("stageRulesBodyText").text.Contains("前哨巡逻队"), "Missing stage rules text");
                    Next(); break;
                case 1:
                    Shot("Rules"); Next(); break;
                case 2:
                    Click(Ref<Button>("stageRulesCloseButton"));
                    Assert(!Ref<GameObject>("panelStageRules").activeSelf, "Rules close failed");
                    Click(Ref<Button>("deployButton"));
                    Assert(Ref<TMP_Text>("deployCountText").text.Contains("4 / 5"), "Expected default deployment count 4/5");
                    Next(); break;
                case 3:
                    if (EditorApplication.timeSinceStartup - _stepStart < .45) break;
                    Shot("Deploy"); Next(); break;
                case 4:
                    var grid = Ref<Transform>("deployGridRoot");
                    Assert(string.Join(",",grid.Cast<Transform>().Select(t=>t.name))=="Slot_7,Slot_4,Slot_1,Slot_8,Slot_5,Slot_2,Slot_9,Slot_6,Slot_3", "Deploy grid order changed");
                    var roster = G("Modals_Layer/Panel_Deploy/RosterList").GetComponent<ScrollRect>();
                    Assert(roster.vertical && !roster.horizontal && roster.content.childCount == 16 && roster.content.GetComponent<GridLayoutGroup>().constraintCount == 4 && roster.viewport.GetComponent<RectMask2D>(), "Roster scroll layout incorrect");
                    var inactiveItems = roster.content.Cast<Transform>().Where(t=>!t.gameObject.activeSelf).ToArray();
                    foreach (var item in inactiveItems) item.gameObject.SetActive(true);
                    Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(roster.content);
                    Assert(roster.content.rect.height > roster.viewport.rect.height, "Roster does not scroll when full");
                    float top = roster.content.anchoredPosition.y; roster.verticalNormalizedPosition = 0;
                    Assert(roster.content.anchoredPosition.y > top + 10, "Roster bottom row cannot be scrolled into view");
                    roster.verticalNormalizedPosition = 1;
                    foreach (var item in inactiveItems) item.gameObject.SetActive(false);
                    Click(grid.Find("Slot_1").GetComponent<Button>());
                    Click(Ref<Button>("deployExitButton"));
                    Assert(!Ref<GameObject>("panelDeploy").activeSelf, "Deploy Exit did not close");
                    Click(Ref<Button>("deployButton"));
                    Assert(Ref<TMP_Text>("deployCountText").text.Contains("4 / 5"), "Deploy Exit did not restore snapshot");
                    var reserve = (Button)_view.FindProperty("rosterButtons").GetArrayElementAtIndex(4).objectReferenceValue;
                    Click(reserve); Click(grid.Find("Slot_3").GetComponent<Button>());
                    Assert(Ref<TMP_Text>("deployCountText").text.Contains("5 / 5"), "Selecting and deploying a roster unit did not update the count");
                    Click(Ref<Button>("deployConfirmButton"));
                    Assert(!Ref<GameObject>("panelDeploy").activeSelf, "Deploy Save did not close");
                    Click(Ref<Button>("deployButton"));
                    Assert(Ref<TMP_Text>("deployCountText").text.Contains("5 / 5"), "Deploy Save did not retain edits");
                    Click(Ref<Button>("deployConfirmButton"));
                    Notes.Add("Rules open/close; deployment click, 4×4 scroll structure, restore and save passed");
                    Click(Ref<Button>("startBattleButton")); Next(); break;
                case 5:
                    var hud = Ref<GameObject>("combatHudRoot");
                    Assert(hud.activeInHierarchy && !G("Panel_PlayerBuffBar").activeSelf && !G("Panel_EnemyBuffBar").activeSelf, "Combat HUD or legacy bars in wrong state");
                    var round = G("CombatHudRoot/CombatTurnQueue/RoundAndFirstMover/RoundCounter").GetComponent<TMP_Text>();
                    var floating = _canvas.GetComponentsInChildren<TMP_Text>().Any(t=>t.name=="FloatingFeedback" && !string.IsNullOrEmpty(t.text));
                    var hot = new[]{"PlayerQueue","EnemyQueue"}.Any(n=>G("CombatHudRoot/CombatTurnQueue/" + n + "/QueueText").GetComponent<TMP_Text>().text.Contains("#FDE047"));
                    if (!(round.text.StartsWith("R") && round.text != "R0" && floating && hot)) break;
                    var log = G("CombatHudRoot/BattleLogPanel/LogBody");
                    Click(G("CombatHudRoot/BattleLogPanel/Btn_ToggleBattleLog").GetComponent<Button>());
                    Assert(log.activeInHierarchy && log.GetComponentInChildren<TMP_Text>().text.Contains("[R"), "Log did not open or receive battle events");
                    foreach(string board in new[]{"Grid_Player","Grid_Enemy"})
                    {
                        var bounds=Bounds((RectTransform)G(board+"/BoardArtwork").transform);
                        Assert(!bounds.Overlaps(Bounds((RectTransform)G("CombatHudRoot/CombatTurnQueue").transform)) && !bounds.Overlaps(Bounds((RectTransform)log.transform)) && !bounds.Overlaps(Bounds((RectTransform)Ref<Button>("skipBattleButton").transform)), "Combat controls overlap " + board);
                    }
                    var slot = G("Grid_Player/Slot_1");
                    Assert(HasUnit(slot.GetComponent("UnitSlotView")), "Hover test slot empty");
                    var rect=(RectTransform)slot.transform;
                    var data = new PointerEventData(EventSystem.current){position = RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center))};
                    var hits=new List<RaycastResult>(); EventSystem.current.RaycastAll(data,hits);
                    Assert(hits.Count>0 && hits[0].gameObject==slot, "Hover raycast did not hit board slot; top=" + (hits.Count>0?hits[0].gameObject.name:"none"));
                    ExecuteEvents.Execute<IPointerEnterHandler>(slot,data,(h,e)=>h.OnPointerEnter((PointerEventData)e));
                    var tip=G("UnitHoverTooltip/TooltipRoot");
                    Assert(tip.activeInHierarchy && tip.GetComponentsInChildren<Graphic>().All(g=>!g.raycastTarget), "Tooltip missing or blocking raycasts");
                    ExecuteEvents.Execute<IPointerExitHandler>(slot,data,(h,e)=>h.OnPointerExit((PointerEventData)e));
                    Assert(!tip.activeSelf, "Tooltip did not close on pointer exit");
                    Notes.Add("R counter, gold active queue, floating feedback, log, tooltip raycast and board clearance passed");
                    Next(); break;
                case 6: Shot("Combat"); Next(); break;
                case 7: Click(Ref<Button>("skipBattleButton")); Next(); break;
                case 8:
                    if (Ref<GameObject>("combatHudRoot").activeSelf) break;
                    Assert(Ref<GameObject>("panelResult").activeSelf, "Skip did not lead to result");
                    Assert(Ref<TMP_Text>("resultTitleText").text.EndsWith("Win"), "Stage 1 smoke match did not win: " + Ref<TMP_Text>("resultTitleText").text);
                    Assert(Ref<TMP_Text>("restartButtonLabel").text == "下一关", "Intermediate Win does not offer Next Stage");
                    Shot("Result"); Next(); break;
                case 9:
                    Click(Ref<Button>("restartButton"));
                    Assert(Ref<GameObject>("panelBuffDraft").activeInHierarchy && !Ref<Button>("buffDraftCloseButton").gameObject.activeSelf, "Draft unavailable or skip enabled");
                    Assert(Ref<TMP_Text>("buffDraftTitleText").text == "选择Buff", "Draft title incorrect");
                    Assert(Ref<GameObject>("buffChoiceCardsRoot").GetComponentsInChildren<Button>().Length == 3, "Expected three active cards");
                    Assert(!((Button)_view.FindProperty("buffChoiceButtons").GetArrayElementAtIndex(0).objectReferenceValue).gameObject.activeSelf, "Legacy card leaked into metadata view");
                    Next(); break;
                case 10: Shot("Buff"); Next(); break;
                case 11:
                    Click(Ref<GameObject>("buffChoiceCardsRoot").GetComponentsInChildren<Button>()[0]);
                    Assert(!Ref<GameObject>("panelBuffDraft").activeSelf && Ref<TMP_Text>("headerStatusText").text.Contains("2"), "Buff selection did not advance to stage 2");
                    var showResult = _canvas.GetComponent("MainBattleView");
                    showResult.GetType().GetMethod("ShowResultModal").Invoke(showResult,new object[]{false,"验证战败结果",null});
                    Assert(Ref<TMP_Text>("resultTitleText").text.EndsWith("Lose") && Ref<TMP_Text>("restartButtonLabel").text=="重新开始", "Lose controls incorrect");
                    Click(Ref<Button>("resultReturnMainButton"));
                    Assert(!Ref<GameObject>("panelResult").activeSelf && Ref<TMP_Text>("headerStatusText").text.Contains("1"), "Return to main did not reset run");
                    Notes.Add("Skip → Win → Next Stage → 3 metadata cards → Stage 2; Lose labeling and Return Main passed");
                    Assert(Errors.Count==0,"Play Mode errors detected"); Finish(null); break;
            }
        }
        catch(Exception e) { Finish(e.ToString()); }
    }
}
