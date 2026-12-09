using System;
using System.Collections.Generic;
using StarFormation.Battle;
using StarFormation.Config;
using StarFormation.Save;
using StarFormation.Session;
using UnityEngine;

namespace StarFormation.Bridge
{
    /// <summary>
    /// Minimal scene glue: owns a <see cref="StageController"/> and exposes inspector-friendly hooks so a
    /// flat UI (buttons/text) can drive the loop without knowing the core internals. This file only wires
    /// references and forwards calls; all decisions live in <see cref="StageController"/>. No user-facing
    /// copy is produced here (text fields are filled by the scene/UI layer).
    /// </summary>
    public sealed class StageSceneBridge : MonoBehaviour
    {
        [Header("Inputs")]
        [Tooltip("Selected stage config for this scene.")]
        [SerializeField] private StageConfig stage;

        [SerializeField] private int seed;

        private int _retryCount;
        private IReadOnlyList<FormationEntry> _playerFormation = Array.Empty<FormationEntry>();
        private BattleTeam _enemyTeam;
        private StageController _controller;
        private SaveService _injectedSaveService;

        /// <summary>Injects a custom save service (for tests or non-default save directories).</summary>
        public void SetSaveService(SaveService saveService) => _injectedSaveService = saveService;

        public StageController Controller => EnsureController();
        public GameSessionResult LastResult { get; private set; }

        /// <summary>Mirrors <see cref="StageController.StateChanged"/> for UI binding.</summary>
        public event Action<StageViewState> StateChanged;

        /// <summary>Mirrors <see cref="StageController.StageResolved"/> for UI binding.</summary>
        public event Action<GameSessionResult> StageResolved;

        private StageController EnsureController()
        {
            if (_controller != null) return _controller;
            var rules = new BattleRules();
            _controller = new StageController(_injectedSaveService ?? SaveService.CreateDefault(), rules);
            _controller.StateChanged += OnControllerStateChanged;
            _controller.StageResolved += OnControllerStageResolved;
            return _controller;
        }

        private void OnDestroy()
        {
            if (_controller == null) return;
            _controller.StateChanged -= OnControllerStateChanged;
            _controller.StageResolved -= OnControllerStageResolved;
        }

        private void OnControllerStateChanged(StageViewState state) => StateChanged?.Invoke(state);

        private void OnControllerStageResolved(GameSessionResult result)
        {
            LastResult = result;
            StageResolved?.Invoke(result);
        }

        // ---- Button hooks ----

        /// <summary>Sets the player formation (2x3) shown/used by this bridge.</summary>
        public void SetPlayerFormation(IReadOnlyList<FormationEntry> formation)
            => _playerFormation = formation ?? Array.Empty<FormationEntry>();

        /// <summary>Sets the enemy team shown/used by this bridge.</summary>
        public void SetEnemyTeam(BattleTeam team) => _enemyTeam = team;

        /// <summary>Load or initialize the save. Returns the resulting view state.</summary>
        public StageViewState LoadOrInitialize() => EnsureController().LoadOrInitialize();

        /// <summary>Evaluate the configured formation against the selected stage for pre-battle hints.</summary>
        public StageViewState SelectStage()
        {
            if (stage == null) throw new InvalidOperationException("StageSceneBridge: no stage assigned.");
            return EnsureController().SelectStage(stage, _playerFormation, _enemyTeam);
        }

        /// <summary>
        /// Run the configured stage. When <paramref name="seed"/> is null (a "retry" click), the bridge
        /// emits a non-repeating seed based on the configured base seed plus a per-instance retry counter,
        /// so repeated retries do not deterministically reproduce the same defeat.
        /// </summary>
        public GameSessionResult StartBattle(int? seed = null)
        {
            if (stage == null) throw new InvalidOperationException("StageSceneBridge: no stage assigned.");
            if (_enemyTeam == null) throw new InvalidOperationException("StageSceneBridge: no enemy team assigned.");

            int effectiveSeed = seed ?? (this.seed + _retryCount++);
            var selection = new StageSelection(stage, _playerFormation, _enemyTeam);
            return EnsureController().StartBattle(selection, effectiveSeed);
        }

        /// <summary>Effective deploy limit for the selected stage (min of stage limit and rules cap).</summary>
        public int EffectiveDeployLimit() => stage != null ? EnsureController().EffectiveDeployLimit(stage) : 0;
    }
}