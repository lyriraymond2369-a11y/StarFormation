using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
internal static class EnemyDetailSceneVerification
{
    private const string State = "EnemyDetailVerification.State";
    private const string Result = "EnemyDetailVerification.Result";
    private static int _frames, _step;
    private static double _start;
    private static Transform _canvas, _root;
    private static Component _presenter;
    private static SerializedObject _view;
    private static Button _button;
    private static readonly List<string> Notes = new List<string>();

    static EnemyDetailSceneVerification()
    {
        var state = SessionState.GetString(State, "");
        if (state == "Armed") EditorApplication.delayCall += () => { SessionState.SetString(State, "Entering"); EditorApplication.isPlaying = true; };
        if (state != "Entering") return;
        EditorApplication.playModeStateChanged += OnMode;
        if (EditorApplication.isPlaying) OnMode(PlayModeStateChange.EnteredPlayMode);
    }

    private static void OnMode(PlayModeStateChange mode)
    {
        if (mode != PlayModeStateChange.EnteredPlayMode) return;
        EditorApplication.playModeStateChanged -= OnMode;
        _start = EditorApplication.timeSinceStartup;
        SessionState.SetString(State, "Running");
        EditorApplication.update += Tick;
    }

    private static Button ButtonRef(string key) => (Button)_view.FindProperty(key).objectReferenceValue;
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static Rect Bounds(Transform t)
    {
        var corners = new Vector3[4]; ((RectTransform)t).GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }
    private static void CheckLayout(string stage)
    {
        Canvas.ForceUpdateCanvases();
        var b = Bounds(_button.transform);
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = b.center }, hits);
        var top = hits.FirstOrDefault().gameObject;
        Notes.Add($"{stage}: screen {Screen.width}x{Screen.height}; bounds {b}; active {_button.isActiveAndEnabled}; hit {top?.name}");
        Require(_button.isActiveAndEnabled && _button.IsInteractable() && top == _button.gameObject, stage + " button not accessible");
        Require(b.width > 0 && b.height > 0 && b.xMin >= 0 && b.yMin >= 0 && b.xMax <= Screen.width && b.yMax <= Screen.height, "Out of screen");
        foreach (var key in new[] { "characterInfoButton", "deployButton", "startBattleButton", "stageRulesButton" })
            Require(!b.Overlaps(Bounds(ButtonRef(key).transform)), "Overlaps " + key);
        foreach (var name in new[] { "Grid_Player", "Grid_Enemy" })
            Require(!b.Overlaps(Bounds(_root.Find(name))), "Overlaps " + name);
    }
    private static void CheckOverlay(Transform overlay)
    {
        Canvas.ForceUpdateCanvases();
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Bounds(_button.transform).center }, hits);
        var hit = hits.FirstOrDefault().gameObject;
        Notes.Add($"{overlay?.name}: active {overlay?.gameObject.activeInHierarchy}; top hit {hit?.name}");
        Require(overlay != null && overlay.gameObject.activeInHierarchy && hit != null && (hit.transform == overlay || hit.transform.IsChildOf(overlay)), "Overlay did not block the button");
    }
    private static void Tick()
    {
        if (++_frames < 5) return;
        try
        {
            Require(EditorApplication.timeSinceStartup - _start < 15, "Timed out at step " + _step);
            switch (_step++)
            {
                case 0:
                    _canvas = SceneManager.GetActiveScene().GetRootGameObjects().Single(g => g.name == "MainCanvas").transform;
                    _root = _canvas.Find("MainPageRoot");
                    _presenter = _canvas.GetComponent("GameSessionPresenter");
                    _view = new SerializedObject(_canvas.GetComponent("MainBattleView"));
                    _button = ButtonRef("enemyDetailButton");
                    Require(_button != null && _button.transform == _root.Find("Btn_EnemyDetail"), "Missing serialized binding");
                    Require(!_canvas.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Btn_EnemyDetail_Runtime"), "Fallback button created");
                    _presenter.GetType().GetMethod("StartNewRun", new[] { typeof(int) }).Invoke(_presenter, new object[] { 271 });
                    break;
                case 1:
                    CheckLayout("Prep");
                    ScreenCapture.CaptureScreenshot("Assets/EnemyDetailVerificationPrep.png");
                    break;
                case 2:
                    ButtonRef("characterInfoButton").onClick.Invoke();
                    break;
                case 3:
                    var character = _root.Find("CharacterInfoPage");
                    CheckOverlay(character);
                    var view = character.GetComponent("CharacterInfoPageView");
                    view.GetType().GetMethod("Close").Invoke(view, null);
                    _button.onClick.Invoke();
                    break;
                case 4:
                    var page = (Component)_presenter.GetType().GetProperty("EnemyDetailPage").GetValue(_presenter);
                    CheckOverlay(page.transform);
                    page.GetType().GetMethod("Close").Invoke(page, null);
                    ButtonRef("startBattleButton").onClick.Invoke();
                    break;
                case 5:
                    var playing = (bool)_presenter.GetType().GetField("_isBattlePlaying", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_presenter);
                    Require(playing, "Battle did not start");
                    CheckLayout("Combat");
                    ScreenCapture.CaptureScreenshot("Assets/EnemyDetailVerificationCombat.png");
                    break;
                case 7:
                    Finish("PASS"); break;
            }
        }
        catch (Exception e) { Finish("FAIL " + e); }
    }
    private static void Finish(string status)
    {
        EditorApplication.update -= Tick;
        SessionState.SetString(Result, status + " | " + string.Join(" | ", Notes));
        SessionState.SetString(State, "Done");
        EditorApplication.isPlaying = false;
    }
}
