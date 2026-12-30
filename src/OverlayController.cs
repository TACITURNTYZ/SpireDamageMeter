using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireDamageMeter;

/// <summary>
/// Pure C# controller hosting a built-in Godot CanvasLayer on NGame.
/// Avoids custom Node subclassing so Godot 4.5 (MegaDot) invokes every frame tick
/// and input hook natively with zero Godot.NET.Sdk source-generator dependency.
/// </summary>
internal sealed class OverlayController
{
    public const int OverlayLayer = 65;

    private static OverlayController? _instance;

    private CanvasLayer? _layer;
    private MeterPanel? _panel;
    private SceneTree? _connectedTree;
    private Callable _frameCallable;
    private bool _frameConnected;

    private RunManager? _subscribedRunMgr;
    private CombatManager? _subscribedCombatMgr;
    private MeterSnapshot? _pendingSnapshot;
    private bool _hasPendingSnapshot;
    private readonly object _pendingLock = new();

    private ulong _lastTickUsec;
    private float _pollTimer;

    public static void AttachTo(NGame game)
    {
        if (_instance != null && _instance._layer != null && GodotObject.IsInstanceValid(_instance._layer))
            return;

        try
        {
            var ctrl = new OverlayController();
            ctrl.Mount(game);
            _instance = ctrl;
        }
        catch (Exception ex)
        {
            Log.Error($"[SpireDamageMeter] Failed to mount overlay: {ex}");
        }
    }

    public static void EnsureAttached()
    {
        if (_instance != null && _instance._layer != null && GodotObject.IsInstanceValid(_instance._layer))
            return;

        NGame? game = NGame.Instance;
        if (game != null && GodotObject.IsInstanceValid(game))
            AttachTo(game);
    }

    public static void HandleInput(InputEvent inputEvent)
    {
        if (inputEvent is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
        {
            if (keyEvent.Keycode == Key.F7)
            {
                EnsureAttached();
                var inst = _instance;
                if (inst?._panel == null || !GodotObject.IsInstanceValid(inst._panel.Root))
                    return;

                // Ignore F7 while user is typing in a text input box.
                Control? focus = inst._layer?.GetViewport()?.GuiGetFocusOwner();
                if (focus is LineEdit || focus is TextEdit)
                    return;

                Log.Info("[SpireDamageMeter] F7 pressed — toggling panel.");
                inst._panel.ToggleCollapsed();
                inst._layer?.GetViewport()?.SetInputAsHandled();
            }
        }
    }

    public static void SyncTopBarMargin(NRun? runNode)
    {
        if (_instance?._panel == null || !GodotObject.IsInstanceValid(_instance._panel.Root))
            return;

        float margin = 78f;
        try
        {
            NTopBar? topBar = runNode?.GlobalUi?.TopBar;
            if (topBar != null && GodotObject.IsInstanceValid(topBar))
            {
                Rect2 rect = topBar.GetGlobalRect();
                if (rect.Size.Y > 10f && rect.End.Y < 220f)
                {
                    margin = rect.End.Y + 10f;
                }
            }
        }
        catch
        {
            // Keep default safe margin below top bar.
        }

        _instance._panel.SetTopMargin(margin);
    }

    public static void NotifyRelocalize()
    {
        if (_instance?._panel != null && GodotObject.IsInstanceValid(_instance._panel.Root))
        {
            _instance._panel.RefreshLocale();
        }
    }

    private void Mount(NGame game)
    {
        _layer = new CanvasLayer
        {
            Name = "SpireDamageMeterLayer",
            Layer = OverlayLayer
        };
        game.AddChild(_layer);

        _panel = new MeterPanel(() => DamageTracker.Instance.ManualClear());
        _layer.AddChild(_panel.Root);

        DamageTracker.Instance.SnapshotChanged += OnSnapshotChanged;
        EnsureManagerSubscriptions();

        // Connect to SceneTree.ProcessFrame natively via Callable.From
        SceneTree? tree = game.GetTree();
        if (tree != null)
        {
            _connectedTree = tree;
            _frameCallable = Callable.From(OnProcessFrame);
            tree.Connect(SceneTree.SignalName.ProcessFrame, _frameCallable);
            _frameConnected = true;
        }

        _lastTickUsec = Time.GetTicksUsec();

        // Sync initial state if attached mid-run
        RunState? initialRunState = RunManager.Instance?.DebugOnlyGetState();
        if (initialRunState != null && RunManager.Instance!.IsInProgress)
        {
            DamageTracker.Instance.OnRunStarted(initialRunState);
        }

        Log.Info("[SpireDamageMeter] Overlay mounted natively on NGame (ProcessFrame connected=" + _frameConnected + ").");
    }

    private void OnProcessFrame()
    {
        if (_layer == null || !GodotObject.IsInstanceValid(_layer) || _panel == null || !GodotObject.IsInstanceValid(_panel.Root))
            return;

        ulong now = Time.GetTicksUsec();
        float dt = _lastTickUsec > 0 ? Mathf.Clamp((now - _lastTickUsec) / 1_000_000f, 0.001f, 0.1f) : 0.016f;
        _lastTickUsec = now;

        // Flush any queued damage snapshot cleanly on the Godot main thread.
        MeterSnapshot? snap = null;
        lock (_pendingLock)
        {
            if (_hasPendingSnapshot)
            {
                snap = _pendingSnapshot;
                _hasPendingSnapshot = false;
                _pendingSnapshot = null;
            }
        }

        if (snap != null)
        {
            _panel.ApplySnapshot(snap);
        }

        _panel.Tick(dt);

        // Low-frequency manager & top-bar check (2Hz)
        _pollTimer += dt;
        if (_pollTimer >= 0.5f)
        {
            _pollTimer = 0f;
            EnsureManagerSubscriptions();
            NRun? runNode = NRun.Instance;
            if (runNode != null && GodotObject.IsInstanceValid(runNode))
            {
                SyncTopBarMargin(runNode);
            }
        }
    }

    private void OnSnapshotChanged(MeterSnapshot snapshot)
    {
        lock (_pendingLock)
        {
            _pendingSnapshot = snapshot;
            _hasPendingSnapshot = true;
        }
    }

    private void EnsureManagerSubscriptions()
    {
        RunManager? rm = RunManager.Instance;
        if (rm != null && !ReferenceEquals(rm, _subscribedRunMgr))
        {
            if (_subscribedRunMgr != null)
                _subscribedRunMgr.RunStarted -= OnRunStarted;
            _subscribedRunMgr = rm;
            _subscribedRunMgr.RunStarted += OnRunStarted;
        }

        CombatManager? cm = CombatManager.Instance;
        if (cm != null && !ReferenceEquals(cm, _subscribedCombatMgr))
        {
            UnsubscribeCombat();
            _subscribedCombatMgr = cm;
            _subscribedCombatMgr.CombatSetUp += OnCombatSetUp;
            _subscribedCombatMgr.CombatBegan += OnCombatBegan;
            _subscribedCombatMgr.CombatEnded += OnCombatEnded;
            _subscribedCombatMgr.CombatWon += OnCombatWon;
            _subscribedCombatMgr.TurnStarted += OnTurnStarted;
            _subscribedCombatMgr.PlayerEndedTurn += OnPlayerEndedTurn;
            _subscribedCombatMgr.PlayerUnendedTurn += OnPlayerUnendedTurn;
            _subscribedCombatMgr.AboutToSwitchToEnemyTurn += OnAboutToSwitchToEnemyTurn;
        }
    }

    private void UnsubscribeCombat()
    {
        if (_subscribedCombatMgr == null) return;
        _subscribedCombatMgr.CombatSetUp -= OnCombatSetUp;
        _subscribedCombatMgr.CombatBegan -= OnCombatBegan;
        _subscribedCombatMgr.CombatEnded -= OnCombatEnded;
        _subscribedCombatMgr.CombatWon -= OnCombatWon;
        _subscribedCombatMgr.TurnStarted -= OnTurnStarted;
        _subscribedCombatMgr.PlayerEndedTurn -= OnPlayerEndedTurn;
        _subscribedCombatMgr.PlayerUnendedTurn -= OnPlayerUnendedTurn;
        _subscribedCombatMgr.AboutToSwitchToEnemyTurn -= OnAboutToSwitchToEnemyTurn;
        _subscribedCombatMgr = null;
    }

    private void OnRunStarted(RunState state)
    {
        Log.Info($"[SpireDamageMeter] RunStarted ({state.Players.Count} players).");
        DamageTracker.Instance.OnRunStarted(state);
    }

    private void OnCombatSetUp(CombatState state)
    {
        Log.Info($"[SpireDamageMeter] CombatSetUp ({state.Players.Count} players).");
        DamageTracker.Instance.OnCombatStarted(state);
    }

    private void OnCombatBegan(CombatState state)
    {
        DamageTracker.Instance.RefreshPlayersFromState(state, state?.RunState);
    }

    private void OnCombatEnded(CombatRoom _)
    {
        DamageTracker.Instance.OnCombatEnded();
    }

    private void OnCombatWon(CombatRoom _)
    {
        DamageTracker.Instance.OnCombatEnded();
    }

    private void OnTurnStarted(CombatState state)
    {
        DamageTracker.Instance.OnTurnStarted(state);
    }

    private void OnPlayerEndedTurn(Player player, bool _)
    {
        DamageTracker.Instance.OnPlayerEndedTurn(player);
    }

    private void OnPlayerUnendedTurn(Player player)
    {
        DamageTracker.Instance.OnPlayerUnendedTurn(player);
    }

    private void OnAboutToSwitchToEnemyTurn(CombatState _)
    {
        DamageTracker.Instance.OnSwitchToEnemyTurn();
    }
}
