using Godot;

namespace SpireDamageMeter;

/// <summary>
/// Pure built-in Godot 4 node composition for the top-right dark-gold glass damage overlay.
/// NO Control subclassing — driven by OverlayController via SceneTree.ProcessFrame!
/// </summary>
internal sealed class MeterPanel
{
    private const float PanelWidth = 276f;
    private const float CollapsedWidth = 104f;
    private const float CollapsedHeight = 28f;
    private const int MaxVisibleRowsPerSection = 4;
    private const float HeaderHeight = 30f;
    private const float SectionHeaderHeight = 19f;
    private const float RowPitch = MeterRow.RowHeight + 2f;
    private const float HorizontalPad = 10f;
    private const float BottomPad = 8f;
    private const float DividerHeight = 9f;
    private const float TopDividerHeight = 5f;
    private const float CardVerticalMargin = 12f;
    private const float RightMargin = 14f;
    private const float FallbackTopMargin = 78f;

    private static readonly Color GlassBg = new(0.055f, 0.064f, 0.092f, 0.88f);
    private static readonly Color GoldBorder = Color.FromHtml("#C49D52");
    private static readonly Color IvoryGold = Color.FromHtml("#EFE0BD");
    private static readonly Color SectionMuted = new(0.76f, 0.74f, 0.68f, 0.80f);
    private static readonly Color SumMuted = new(0.84f, 0.77f, 0.58f, 0.82f);

    public Control Root { get; }

    private readonly PanelContainer _expandedCard;
    private readonly Label _titleLbl;
    private readonly Label _combatTitleLbl;
    private readonly Label _runTitleLbl;
    private readonly Button _clearBtn;
    private readonly Button _collapseBtn;
    private readonly Label _combatTotalLbl;
    private readonly Label _runTotalLbl;
    private readonly ScrollContainer _combatScroll;
    private readonly ScrollContainer _runScroll;
    private readonly Control _combatRowsHost;
    private readonly Control _runRowsHost;
    private readonly Label _emptyHint;
    private readonly Control _bodyContainer;
    private readonly Button _collapsedPill;

    // Floating dark-gold glass tooltip card (rendered smoothly beside hovered row)
    private readonly PanelContainer _tooltipCard;
    private readonly StyleBoxFlat _tooltipStyle;
    private readonly VBoxContainer _tooltipVBox;
    private MeterRow? _hoveredRow;
    private float _tooltipAlpha;

    private readonly Dictionary<ulong, MeterRow> _combatRows = new();
    private readonly Dictionary<ulong, MeterRow> _runRows = new();
    private readonly Action _onManualClearRequested;

    private bool _isCollapsed;
    private bool _manuallyShown;
    private bool _isClearing;
    private bool _hasVisibleData;
    private bool _canManualClear;
    private float _targetPanelHeight;
    private float _currentPanelHeight;
    private float _targetCombatHostHeight = MeterRow.RowHeight;
    private float _targetRunHostHeight = MeterRow.RowHeight;
    private float _currentCombatHostHeight = MeterRow.RowHeight;
    private float _currentRunHostHeight = MeterRow.RowHeight;
    private float _topMargin = FallbackTopMargin;
    private float _lastViewportW;
    private float _lastViewportH;
    private Tween? _toggleTween;
    private Tween? _clearTween;

    public MeterPanel(Action onManualClearRequested)
    {
        _onManualClearRequested = onManualClearRequested;

        Root = new Control
        {
            Name = "SpireDamageMeterPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Size = new Vector2(PanelWidth, HeaderHeight + 120f),
            Visible = false,
            Modulate = new Color(1f, 1f, 1f, 0f)
        };

        // --- Expanded dark-gold glass card ---
        _expandedCard = new PanelContainer
        {
            Name = "ExpandedCard",
            Size = new Vector2(PanelWidth, _currentPanelHeight),
            CustomMinimumSize = new Vector2(PanelWidth, HeaderHeight),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _expandedCard.AddThemeStyleboxOverride("panel", CreateGlassCardStyle(11, 0.46f));
        Root.AddChild(_expandedCard);

        var rootVBox = new VBoxContainer();
        rootVBox.AddThemeConstantOverride("separation", 0);
        _expandedCard.AddChild(rootVBox);

        // Header bar
        var header = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, HeaderHeight),
            Alignment = BoxContainer.AlignmentMode.Center
        };
        header.AddThemeConstantOverride("separation", 5);
        rootVBox.AddChild(header);

        header.AddChild(CreateSwordEmblem());

        _titleLbl = new Label
        {
            Text = Loc.Title,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        Loc.ApplyFont(_titleLbl, bold: true);
        _titleLbl.AddThemeColorOverride("font_color", IvoryGold);
        _titleLbl.AddThemeFontSizeOverride("font_size", 13);
        header.AddChild(_titleLbl);

        // Manual clear button (enabled ONLY after a run ends)
        _clearBtn = CreateHeaderPillButton(Loc.ClearButton, 44f, 20f);
        _clearBtn.Disabled = true;
        _clearBtn.TooltipText = Loc.ClearDisabledTip;
        _clearBtn.Pressed += OnClearPressed;
        header.AddChild(_clearBtn);

        // Collapse button
        _collapseBtn = CreateHeaderPillButton("－", 22f, 20f);
        _collapseBtn.TooltipText = Loc.CollapseTip;
        _collapseBtn.Pressed += ToggleCollapsed;
        header.AddChild(_collapseBtn);

        // Body container
        _bodyContainer = new Control
        {
            ClipContents = true,
            CustomMinimumSize = new Vector2(0f, 36f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        rootVBox.AddChild(_bodyContainer);

        var bodyVBox = new VBoxContainer
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetLeft = 0f,
            OffsetRight = 0f
        };
        bodyVBox.AddThemeConstantOverride("separation", 2);
        _bodyContainer.AddChild(bodyVBox);

        bodyVBox.AddChild(CreateGoldDivider(TopDividerHeight));

        // Section 1: Current Combat
        var combatHeader = CreateSectionHeader(Loc.SectionCombat, out _combatTitleLbl, out _combatTotalLbl);
        bodyVBox.AddChild(combatHeader);

        _combatScroll = CreateRowScrollContainer();
        bodyVBox.AddChild(_combatScroll);

        float defaultRowW = PanelWidth - HorizontalPad * 2f - 4f;
        _combatRowsHost = new Control
        {
            Name = "CombatRowsHost",
            CustomMinimumSize = new Vector2(defaultRowW, MeterRow.RowHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        _combatScroll.AddChild(_combatRowsHost);

        _emptyHint = new Label
        {
            Text = Loc.EmptyHint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visible = true,
            AnchorRight = 1f,
            AnchorBottom = 1f
        };
        Loc.ApplyFont(_emptyHint);
        _emptyHint.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.80f, 0.55f));
        _emptyHint.AddThemeFontSizeOverride("font_size", 11);
        _combatRowsHost.AddChild(_emptyHint);

        bodyVBox.AddChild(CreateGoldDivider(DividerHeight));

        // Section 2: Run Total
        var runHeader = CreateSectionHeader(Loc.SectionRun, out _runTitleLbl, out _runTotalLbl);
        bodyVBox.AddChild(runHeader);

        _runScroll = CreateRowScrollContainer();
        bodyVBox.AddChild(_runScroll);

        _runRowsHost = new Control
        {
            Name = "RunRowsHost",
            CustomMinimumSize = new Vector2(defaultRowW, MeterRow.RowHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        _runScroll.AddChild(_runRowsHost);

        // --- Collapsed corner pill ---
        _collapsedPill = new Button
        {
            Name = "CollapsedPill",
            Text = $"⚔ {Loc.CollapsedLabel} ▾",
            TooltipText = Loc.ExpandTip,
            Visible = false,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            Size = new Vector2(CollapsedWidth, CollapsedHeight),
            CustomMinimumSize = new Vector2(CollapsedWidth, CollapsedHeight),
            Position = new Vector2(PanelWidth - CollapsedWidth, 0f),
            Modulate = new Color(1f, 1f, 1f, 0f)
        };
        Loc.ApplyFont(_collapsedPill, bold: true);
        StyleCollapsedPill(_collapsedPill);
        _collapsedPill.Pressed += ToggleCollapsed;
        Root.AddChild(_collapsedPill);

        // --- Floating Tooltip Card (to the left of the panel) ---
        _tooltipStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.055f, 0.065f, 0.095f, 0.96f),
            BorderColor = ColorHelper.WithAlpha(GoldBorder, 0.68f),
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 8,
            CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8,
            CornerRadiusBottomRight = 8,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 8,
            ContentMarginBottom = 8,
            ShadowColor = new Color(0f, 0f, 0f, 0.55f),
            ShadowSize = 10
        };
        _tooltipCard = new PanelContainer
        {
            Name = "TooltipCard",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            Modulate = new Color(1f, 1f, 1f, 0f),
            ZIndex = 10
        };
        _tooltipCard.AddThemeStyleboxOverride("panel", _tooltipStyle);
        _tooltipVBox = new VBoxContainer();
        _tooltipVBox.AddThemeConstantOverride("separation", 3);
        _tooltipCard.AddChild(_tooltipVBox);
        Root.AddChild(_tooltipCard);

        ApplyClearButtonStyle(enabled: false);
        _targetPanelHeight = ComputePanelHeight(1, 1);
        _currentPanelHeight = _targetPanelHeight;
        ApplyHeights();
        RepositionTopRight();
    }

    private static float ComputePanelHeight(int visibleCombatRows, int visibleRunRows)
    {
        float combatH = Math.Max(1, visibleCombatRows) * RowPitch - 2f;
        float runH = Math.Max(1, visibleRunRows) * RowPitch - 2f;
        float bodyH =
            TopDividerHeight + 2f +
            SectionHeaderHeight + 2f + combatH + 2f +
            DividerHeight + 2f +
            SectionHeaderHeight + 2f + runH +
            BottomPad;
        return HeaderHeight + CardVerticalMargin + bodyH;
    }

    public void SetTopMargin(float topMargin)
    {
        float clamped = Mathf.Clamp(topMargin, 58f, 180f);
        if (Mathf.Abs(clamped - _topMargin) > 1f)
        {
            _topMargin = clamped;
            RepositionTopRight();
        }
    }

    public void RefreshLocale()
    {
        _titleLbl.Text = Loc.Title;
        Loc.ApplyFont(_titleLbl, bold: true);
        _combatTitleLbl.Text = Loc.SectionCombat;
        Loc.ApplyFont(_combatTitleLbl);
        _runTitleLbl.Text = Loc.SectionRun;
        Loc.ApplyFont(_runTitleLbl);
        _clearBtn.Text = Loc.ClearButton;
        Loc.ApplyFont(_clearBtn);
        _clearBtn.TooltipText = _canManualClear ? Loc.ClearEnabledTip : Loc.ClearDisabledTip;
        _collapseBtn.TooltipText = Loc.CollapseTip;
        Loc.ApplyFont(_collapseBtn);
        _emptyHint.Text = Loc.EmptyHint;
        Loc.ApplyFont(_emptyHint);
        _collapsedPill.Text = $"⚔ {Loc.CollapsedLabel} ▾";
        _collapsedPill.TooltipText = Loc.ExpandTip;
        Loc.ApplyFont(_collapsedPill, bold: true);
        Loc.ApplyFont(_combatTotalLbl);
        Loc.ApplyFont(_runTotalLbl);

        foreach (var row in _combatRows.Values) row.RefreshLocaleFont();
        foreach (var row in _runRows.Values) row.RefreshLocaleFont();
    }

    public void ToggleCollapsed()
    {
        if (_isClearing) return;

        // If user presses F7 before first combat (no data yet), toggle an empty preview card
        // so the user always gets immediate visual feedback that the mod & hotkey work!
        if (!_hasVisibleData)
        {
            _manuallyShown = !_manuallyShown;
            _isCollapsed = false;
            _toggleTween?.Kill();
            _toggleTween = Root.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);

            if (_manuallyShown)
            {
                _targetCombatHostHeight = MeterRow.RowHeight;
                _targetRunHostHeight = MeterRow.RowHeight;
                _currentCombatHostHeight = _targetCombatHostHeight;
                _currentRunHostHeight = _targetRunHostHeight;
                _targetPanelHeight = ComputePanelHeight(1, 1);
                _currentPanelHeight = _targetPanelHeight;
                ApplyHeights();

                Root.Visible = true;
                _expandedCard.Visible = true;
                _collapsedPill.Visible = false;
                _expandedCard.Modulate = Colors.White;
                _expandedCard.Position = Vector2.Zero;
                _emptyHint.Visible = true;
                RepositionTopRight();
                _toggleTween.TweenProperty(Root, "modulate:a", 1f, 0.22f);
            }
            else
            {
                _toggleTween.TweenProperty(Root, "modulate:a", 0f, 0.18f);
                _toggleTween.Chain().TweenCallback(Callable.From(() =>
                {
                    if (!_hasVisibleData && !_manuallyShown) Root.Visible = false;
                }));
            }
            return;
        }

        _isCollapsed = !_isCollapsed;
        if (_isCollapsed) ClearHoverTooltip();

        _toggleTween?.Kill();
        _toggleTween = Root.CreateTween().SetParallel(true).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);

        if (_isCollapsed)
        {
            _collapsedPill.Visible = true;
            _collapsedPill.Position = new Vector2(PanelWidth - CollapsedWidth, -4f);

            _toggleTween.TweenProperty(_expandedCard, "modulate:a", 0f, 0.18f);
            _toggleTween.TweenProperty(_expandedCard, "position:y", -8f, 0.20f);
            _toggleTween.TweenProperty(_collapsedPill, "modulate:a", 1f, 0.22f).SetDelay(0.05f);
            _toggleTween.TweenProperty(_collapsedPill, "position:y", 0f, 0.22f).SetDelay(0.05f);
            _toggleTween.Chain().TweenCallback(Callable.From(() =>
            {
                if (_isCollapsed) _expandedCard.Visible = false;
            }));
        }
        else
        {
            _expandedCard.Visible = true;
            _expandedCard.Position = new Vector2(0f, -8f);

            _toggleTween.TweenProperty(_collapsedPill, "modulate:a", 0f, 0.14f);
            _toggleTween.TweenProperty(_collapsedPill, "position:y", -4f, 0.16f);
            _toggleTween.TweenProperty(_expandedCard, "modulate:a", 1f, 0.22f).SetDelay(0.03f);
            _toggleTween.TweenProperty(_expandedCard, "position:y", 0f, 0.24f).SetDelay(0.03f);
            _toggleTween.Chain().TweenCallback(Callable.From(() =>
            {
                if (!_isCollapsed) _collapsedPill.Visible = false;
            }));
        }
    }

    public void ApplySnapshot(MeterSnapshot snapshot, bool snapImmediately = false)
    {
        if (_isClearing) return;

        bool shouldShow = snapshot.HasAnyData;
        bool wasVisible = _hasVisibleData || _manuallyShown;
        _hasVisibleData = shouldShow;
        if (shouldShow) _manuallyShown = false;

        // Clear button strictly enabled ONLY after run ends and data exists.
        bool allowClear = snapshot.CanManualClear && snapshot.HasAnyData;
        if (allowClear != _canManualClear)
        {
            _canManualClear = allowClear;
            _clearBtn.Disabled = !allowClear;
            _clearBtn.TooltipText = allowClear ? Loc.ClearEnabledTip : Loc.ClearDisabledTip;
            ApplyClearButtonStyle(allowClear);
        }

        if (!shouldShow)
        {
            if (!_manuallyShown && Root.Visible)
            {
                ClearHoverTooltip();
                _toggleTween?.Kill();
                _toggleTween = Root.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
                _toggleTween.TweenProperty(Root, "modulate:a", 0f, 0.20f);
                _toggleTween.Chain().TweenCallback(Callable.From(() =>
                {
                    if (!_hasVisibleData && !_manuallyShown) Root.Visible = false;
                }));
            }
            return;
        }

        if (!wasVisible || !Root.Visible)
        {
            Root.Visible = true;
            _expandedCard.Visible = !_isCollapsed;
            _collapsedPill.Visible = _isCollapsed;
            _expandedCard.Modulate = _isCollapsed ? new Color(1, 1, 1, 0) : Colors.White;
            _collapsedPill.Modulate = _isCollapsed ? Colors.White : new Color(1, 1, 1, 0);
            _collapsedPill.Position = new Vector2(PanelWidth - CollapsedWidth, 0f);
            _expandedCard.Position = Vector2.Zero;

            if (snapImmediately)
            {
                Root.Modulate = Colors.White;
            }
            else
            {
                Root.Modulate = new Color(1f, 1f, 1f, 0f);
                _toggleTween?.Kill();
                _toggleTween = Root.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
                _toggleTween.TweenProperty(Root, "modulate:a", 1f, 0.24f);
            }
        }

        _combatTotalLbl.Text = $"Σ {Loc.FormatNumber(snapshot.CombatTotal)}";
        _runTotalLbl.Text = $"Σ {Loc.FormatNumber(snapshot.RunTotal)}";

        SyncSection(_combatRowsHost, _combatRows, snapshot.CombatRows, snapImmediately);
        SyncSection(_runRowsHost, _runRows, snapshot.RunRows, snapImmediately);

        _emptyHint.Visible = snapshot.CombatRows.Count == 0 && snapshot.RunRows.Count == 0;

        int combatCount = Math.Max(1, snapshot.CombatRows.Count);
        int runCount = Math.Max(1, snapshot.RunRows.Count);
        int visibleCombatRows = Math.Min(MaxVisibleRowsPerSection, combatCount);
        int visibleRunRows = Math.Min(MaxVisibleRowsPerSection, runCount);

        float fullCombatH = combatCount * RowPitch - 2f;
        float fullRunH = runCount * RowPitch - 2f;
        float defaultRowW = PanelWidth - HorizontalPad * 2f - 4f;
        _combatRowsHost.CustomMinimumSize = new Vector2(defaultRowW, fullCombatH);
        _runRowsHost.CustomMinimumSize = new Vector2(defaultRowW, fullRunH);

        _targetCombatHostHeight = visibleCombatRows * RowPitch - 2f;
        _targetRunHostHeight = visibleRunRows * RowPitch - 2f;
        _targetPanelHeight = ComputePanelHeight(visibleCombatRows, visibleRunRows);

        if (snapImmediately)
        {
            _currentCombatHostHeight = _targetCombatHostHeight;
            _currentRunHostHeight = _targetRunHostHeight;
            _currentPanelHeight = _targetPanelHeight;
            ApplyHeights();
        }

        if (_hoveredRow != null)
            RebuildTooltip(_hoveredRow);

        RepositionTopRight();
    }

    public void Tick(float dt)
    {
        if (!Root.Visible) return;

        float alpha = 1f - Mathf.Exp(-12f * dt);

        bool heightDirty = false;
        if (Mathf.Abs(_targetCombatHostHeight - _currentCombatHostHeight) > 0.25f)
        {
            _currentCombatHostHeight = Mathf.Lerp(_currentCombatHostHeight, _targetCombatHostHeight, alpha);
            heightDirty = true;
        }
        if (Mathf.Abs(_targetRunHostHeight - _currentRunHostHeight) > 0.25f)
        {
            _currentRunHostHeight = Mathf.Lerp(_currentRunHostHeight, _targetRunHostHeight, alpha);
            heightDirty = true;
        }
        if (Mathf.Abs(_targetPanelHeight - _currentPanelHeight) > 0.25f)
        {
            _currentPanelHeight = Mathf.Lerp(_currentPanelHeight, _targetPanelHeight, alpha);
            heightDirty = true;
        }
        if (heightDirty) ApplyHeights();

        foreach (var row in _combatRows.Values) row.Tick(dt);
        foreach (var row in _runRows.Values) row.Tick(dt);

        // Smooth tooltip fade & anchor
        float tipTarget = _hoveredRow != null && !_isCollapsed ? 1f : 0f;
        if (Mathf.Abs(tipTarget - _tooltipAlpha) > 0.01f)
        {
            _tooltipAlpha = Mathf.Lerp(_tooltipAlpha, tipTarget, 1f - Mathf.Exp(-18f * dt));
            _tooltipCard.Visible = _tooltipAlpha > 0.02f;
            _tooltipCard.Modulate = new Color(1f, 1f, 1f, _tooltipAlpha);
        }
        else if (tipTarget == 0f && _tooltipCard.Visible)
        {
            _tooltipAlpha = 0f;
            _tooltipCard.Visible = false;
        }

        if (_hoveredRow != null && _tooltipCard.Visible)
        {
            PositionTooltipNextTo(_hoveredRow);
        }

        Viewport? vp = Root.GetViewport();
        if (vp != null)
        {
            Vector2 vpSize = vp.GetVisibleRect().Size;
            if (Mathf.Abs(vpSize.X - _lastViewportW) > 1f || Mathf.Abs(vpSize.Y - _lastViewportH) > 1f)
            {
                RepositionTopRight();
            }
        }
    }

    public void ForceResetVisuals()
    {
        ClearHoverTooltip();
        foreach (var row in _combatRows.Values) row.Root.QueueFree();
        foreach (var row in _runRows.Values) row.Root.QueueFree();
        _combatRows.Clear();
        _runRows.Clear();
        _combatTotalLbl.Text = "Σ 0";
        _runTotalLbl.Text = "Σ 0";
        _hasVisibleData = false;
        _manuallyShown = false;
        _canManualClear = false;
        _clearBtn.Disabled = true;
        _clearBtn.TooltipText = Loc.ClearDisabledTip;
        ApplyClearButtonStyle(false);
        Root.Visible = false;
        Root.Modulate = new Color(1f, 1f, 1f, 0f);
    }

    private void OnClearPressed()
    {
        if (!_canManualClear || _isClearing) return;

        _isClearing = true;
        ClearHoverTooltip();
        _clearTween?.Kill();
        _clearTween = Root.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        _clearTween.TweenProperty(Root, "modulate:a", 0f, 0.24f);
        _clearTween.Chain().TweenCallback(Callable.From(() =>
        {
            _isClearing = false;
            _onManualClearRequested();
            ForceResetVisuals();
        }));
    }

    private void OnRowHoverEnter(MeterRow row)
    {
        if (_isCollapsed) return;
        _hoveredRow = row;
        RebuildTooltip(row);
        _tooltipCard.Visible = true;
        PositionTooltipNextTo(row);
    }

    private void OnRowHoverExit(MeterRow row)
    {
        if (ReferenceEquals(_hoveredRow, row))
            _hoveredRow = null;
    }

    private void ClearHoverTooltip()
    {
        _hoveredRow = null;
        _tooltipAlpha = 0f;
        _tooltipCard.Visible = false;
        _tooltipCard.Modulate = new Color(1f, 1f, 1f, 0f);
    }

    private void RebuildTooltip(MeterRow row)
    {
        foreach (Node child in _tooltipVBox.GetChildren())
            child.QueueFree();

        var snap = row.Snapshot;
        _tooltipStyle.BorderColor = ColorHelper.WithAlpha(snap.AccentColor, 0.68f);

        var titleLbl = new Label { Text = $"P{snap.SlotIndex + 1} · {snap.DisplayName}" };
        Loc.ApplyFont(titleLbl, bold: true);
        titleLbl.AddThemeColorOverride("font_color", ColorHelper.Brighten(snap.AccentColor, 0.18f));
        titleLbl.AddThemeFontSizeOverride("font_size", 13);
        _tooltipVBox.AddChild(titleLbl);

        if (!string.IsNullOrWhiteSpace(snap.CharacterName) &&
            !snap.CharacterName.Equals(snap.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            var subLbl = new Label { Text = snap.CharacterName };
            Loc.ApplyFont(subLbl);
            subLbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.72f, 0.66f, 0.85f));
            subLbl.AddThemeFontSizeOverride("font_size", 11);
            _tooltipVBox.AddChild(subLbl);
        }

        double pct = snap.SectionTotal > 0 ? (double)snap.Value / snap.SectionTotal * 100.0 : 0.0;
        AddTooltipRow(Loc.TotalLabel, $"{snap.Value:N0}  ({pct:0.0}%)", Colors.White);
        if (snap.MaxHit > 0)
            AddTooltipRow(Loc.MaxHitLabel, snap.MaxHit.ToString("N0"), new Color(0.95f, 0.84f, 0.58f));
        if (snap.Direct > 0)
            AddTooltipRow(Loc.DirectLabel, snap.Direct.ToString("N0"), new Color(0.88f, 0.88f, 0.92f));
        if (snap.Poison > 0)
            AddTooltipRow(Loc.PoisonLabel, snap.Poison.ToString("N0"), Color.FromHtml("#5FE38C"));
        if (snap.Doom > 0)
            AddTooltipRow(Loc.DoomLabel, snap.Doom.ToString("N0"), Color.FromHtml("#C88CFF"));
        if (snap.Pet > 0)
            AddTooltipRow(Loc.PetLabel, snap.Pet.ToString("N0"), Color.FromHtml("#7AC2FF"));

        _tooltipCard.ResetSize();
    }

    private void AddTooltipRow(string label, string value, Color valueColor)
    {
        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", 14);

        var k = new Label { Text = label, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Loc.ApplyFont(k);
        k.AddThemeColorOverride("font_color", new Color(0.74f, 0.75f, 0.80f, 0.88f));
        k.AddThemeFontSizeOverride("font_size", 11);

        var v = new Label { Text = value, HorizontalAlignment = HorizontalAlignment.Right };
        Loc.ApplyFont(v, bold: true);
        v.AddThemeColorOverride("font_color", valueColor);
        v.AddThemeFontSizeOverride("font_size", 11);

        hb.AddChild(k);
        hb.AddChild(v);
        _tooltipVBox.AddChild(hb);
    }

    private void PositionTooltipNextTo(MeterRow row)
    {
        if (!GodotObject.IsInstanceValid(row.Root)) return;
        Vector2 tipSize = _tooltipCard.GetCombinedMinimumSize();
        float rowLocalY = row.Root.GlobalPosition.Y - Root.GlobalPosition.Y;
        float x = -tipSize.X - 8f;
        float y = Mathf.Max(0f, rowLocalY - 4f);
        _tooltipCard.Position = new Vector2(x, y);
    }

    private void SyncSection(
        Control host,
        Dictionary<ulong, MeterRow> existing,
        IReadOnlyList<PlayerRowSnapshot> snapshots,
        bool snapImmediately)
    {
        float fallbackWidth = Math.Max(180f, PanelWidth - HorizontalPad * 2f - 4f);
        float hostWidth = host.Size.X > 120f ? host.Size.X : fallbackWidth;
        var activeIds = new HashSet<ulong>(snapshots.Count);

        for (int i = 0; i < snapshots.Count; i++)
        {
            var snap = snapshots[i];
            activeIds.Add(snap.NetId);

            if (!existing.TryGetValue(snap.NetId, out MeterRow? row))
            {
                row = new MeterRow(snap.NetId, OnRowHoverEnter, OnRowHoverExit);
                row.SetWidth(hostWidth);
                host.AddChild(row.Root);
                existing[snap.NetId] = row;
                row.ApplySnapshot(snap, i, RowPitch, snapImmediately: true);
            }
            else
            {
                row.SetWidth(hostWidth);
                row.ApplySnapshot(snap, i, RowPitch, snapImmediately);
            }
        }

        List<ulong>? toRemove = null;
        foreach (var kv in existing)
        {
            if (!activeIds.Contains(kv.Key))
            {
                toRemove ??= new List<ulong>();
                toRemove.Add(kv.Key);
            }
        }
        if (toRemove != null)
        {
            foreach (ulong id in toRemove)
            {
                if (ReferenceEquals(_hoveredRow, existing[id])) ClearHoverTooltip();
                existing[id].Root.QueueFree();
                existing.Remove(id);
            }
        }
    }

    private void ApplyHeights()
    {
        _combatScroll.CustomMinimumSize = new Vector2(0f, _currentCombatHostHeight);
        _runScroll.CustomMinimumSize = new Vector2(0f, _currentRunHostHeight);

        float bodyH = Mathf.Max(36f, _currentPanelHeight - HeaderHeight - CardVerticalMargin);
        _bodyContainer.CustomMinimumSize = new Vector2(0f, bodyH);
        _expandedCard.CustomMinimumSize = new Vector2(PanelWidth, _currentPanelHeight);
        _expandedCard.Size = _expandedCard.GetCombinedMinimumSize();
        Root.Size = new Vector2(PanelWidth, _expandedCard.Size.Y);
    }

    private void RepositionTopRight()
    {
        Viewport? vp = Root.GetViewport();
        if (vp == null) return;

        Vector2 vpSize = vp.GetVisibleRect().Size;
        if (vpSize.X <= 0f || vpSize.Y <= 0f) return;

        _lastViewportW = vpSize.X;
        _lastViewportH = vpSize.Y;

        float x = Mathf.Max(8f, vpSize.X - PanelWidth - RightMargin);
        Root.Position = new Vector2(x, _topMargin);
    }

    private static ScrollContainer CreateRowScrollContainer() => new()
    {
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        CustomMinimumSize = new Vector2(0f, MeterRow.RowHeight),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        MouseFilter = Control.MouseFilterEnum.Pass
    };

    private static HBoxContainer CreateSectionHeader(string title, out Label titleLabel, out Label sumLabel)
    {
        var hb = new HBoxContainer { CustomMinimumSize = new Vector2(0f, SectionHeaderHeight) };
        hb.AddThemeConstantOverride("separation", 4);

        titleLabel = new Label
        {
            Text = title,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        Loc.ApplyFont(titleLabel);
        titleLabel.AddThemeColorOverride("font_color", SectionMuted);
        titleLabel.AddThemeFontSizeOverride("font_size", 11);
        hb.AddChild(titleLabel);

        sumLabel = new Label
        {
            Text = "Σ 0",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Loc.ApplyFont(sumLabel);
        sumLabel.AddThemeColorOverride("font_color", SumMuted);
        sumLabel.AddThemeFontSizeOverride("font_size", 11);
        hb.AddChild(sumLabel);

        return hb;
    }

    private static Button CreateHeaderPillButton(string text, float minW, float minH)
    {
        var btn = new Button
        {
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(minW, minH)
        };
        Loc.ApplyFont(btn);
        btn.AddThemeFontSizeOverride("font_size", 11);
        btn.AddThemeColorOverride("font_color", IvoryGold);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);

        btn.AddThemeStyleboxOverride("normal", CreateMiniPillStyle(new Color(1f, 0.94f, 0.80f, 0.06f), ColorHelper.WithAlpha(GoldBorder, 0.25f)));
        btn.AddThemeStyleboxOverride("hover", CreateMiniPillStyle(new Color(1f, 0.92f, 0.72f, 0.16f), ColorHelper.WithAlpha(GoldBorder, 0.62f)));
        btn.AddThemeStyleboxOverride("pressed", CreateMiniPillStyle(new Color(0.85f, 0.68f, 0.34f, 0.26f), ColorHelper.WithAlpha(GoldBorder, 0.82f)));
        btn.AddThemeStyleboxOverride("disabled", CreateMiniPillStyle(new Color(1f, 1f, 1f, 0.02f), new Color(1f, 1f, 1f, 0.08f)));
        return btn;
    }

    private void ApplyClearButtonStyle(bool enabled)
    {
        if (enabled)
        {
            _clearBtn.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
            _clearBtn.AddThemeColorOverride("font_color", Color.FromHtml("#F4D488"));
            _clearBtn.AddThemeColorOverride("font_hover_color", Colors.White);
            _clearBtn.AddThemeStyleboxOverride("normal", CreateMiniPillStyle(new Color(0.82f, 0.62f, 0.26f, 0.18f), ColorHelper.WithAlpha(GoldBorder, 0.68f)));
            _clearBtn.AddThemeStyleboxOverride("hover", CreateMiniPillStyle(new Color(0.90f, 0.68f, 0.30f, 0.32f), ColorHelper.WithAlpha(GoldBorder, 0.95f)));
        }
        else
        {
            _clearBtn.MouseDefaultCursorShape = Control.CursorShape.Forbidden;
            _clearBtn.AddThemeColorOverride("font_disabled_color", new Color(0.76f, 0.76f, 0.80f, 0.50f));
            _clearBtn.AddThemeStyleboxOverride("disabled", CreateMiniPillStyle(new Color(1f, 1f, 1f, 0.02f), new Color(1f, 1f, 1f, 0.08f)));
        }
    }

    private static void StyleCollapsedPill(Button pill)
    {
        pill.AddThemeFontSizeOverride("font_size", 12);
        pill.AddThemeColorOverride("font_color", IvoryGold);
        pill.AddThemeColorOverride("font_hover_color", Colors.White);

        var normal = CreateGlassCardStyle(14, 0.48f);
        normal.ContentMarginLeft = 10;
        normal.ContentMarginRight = 10;
        normal.ContentMarginTop = 3;
        normal.ContentMarginBottom = 3;

        var hover = CreateGlassCardStyle(14, 0.82f);
        hover.BgColor = new Color(0.09f, 0.10f, 0.145f, 0.90f);
        hover.ContentMarginLeft = 10;
        hover.ContentMarginRight = 10;
        hover.ContentMarginTop = 3;
        hover.ContentMarginBottom = 3;

        pill.AddThemeStyleboxOverride("normal", normal);
        pill.AddThemeStyleboxOverride("hover", hover);
        pill.AddThemeStyleboxOverride("pressed", hover);
    }

    private static StyleBoxFlat CreateGlassCardStyle(int radius, float borderAlpha) => new()
    {
        BgColor = GlassBg,
        BorderColor = ColorHelper.WithAlpha(GoldBorder, borderAlpha),
        BorderWidthLeft = 1,
        BorderWidthRight = 1,
        BorderWidthTop = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ContentMarginLeft = HorizontalPad,
        ContentMarginRight = HorizontalPad,
        ContentMarginTop = 5,
        ContentMarginBottom = 7,
        ShadowColor = new Color(0f, 0f, 0f, 0.46f),
        ShadowSize = 12,
        ShadowOffset = new Vector2(0f, 4f)
    };

    private static StyleBoxFlat CreateMiniPillStyle(Color bg, Color border) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = 1,
        BorderWidthRight = 1,
        BorderWidthTop = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 5,
        CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 5,
        CornerRadiusBottomRight = 5,
        ContentMarginLeft = 5,
        ContentMarginRight = 5,
        ContentMarginTop = 1,
        ContentMarginBottom = 1
    };

    private static Control CreateGoldDivider(float height)
    {
        var holder = new Control
        {
            CustomMinimumSize = new Vector2(0f, height),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        var grad = new Gradient();
        grad.SetColor(0, ColorHelper.WithAlpha(GoldBorder, 0f));
        grad.AddPoint(0.5f, ColorHelper.WithAlpha(GoldBorder, 0.36f));
        grad.SetColor(grad.GetPointCount() - 1, ColorHelper.WithAlpha(GoldBorder, 0f));

        var tex = new GradientTexture1D
        {
            Gradient = grad,
            Width = 128
        };

        var rect = new TextureRect
        {
            Texture = tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetTop = -0.5f,
            OffsetBottom = 0.5f,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        holder.AddChild(rect);
        return holder;
    }

    private static Control CreateSwordEmblem()
    {
        var holder = new Control
        {
            CustomMinimumSize = new Vector2(15f, 15f),
            Size = new Vector2(15f, 15f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        Color blade = Color.FromHtml("#E6C87A");
        Color guard = Color.FromHtml("#C49D52");

        holder.AddChild(CreateLine(new Vector2(2.5f, 12.5f), new Vector2(12.5f, 2.5f), blade, 1.8f));
        holder.AddChild(CreateLine(new Vector2(12.5f, 12.5f), new Vector2(2.5f, 2.5f), blade, 1.8f));
        holder.AddChild(CreateLine(new Vector2(3f, 8.8f), new Vector2(6.2f, 12f), guard, 1.5f));
        holder.AddChild(CreateLine(new Vector2(12f, 8.8f), new Vector2(8.8f, 12f), guard, 1.5f));
        return holder;
    }

    private static Line2D CreateLine(Vector2 a, Vector2 b, Color color, float width)
    {
        var line = new Line2D
        {
            DefaultColor = color,
            Width = width,
            Antialiased = true,
            BeginCapMode = Line2D.LineCapMode.Round,
            EndCapMode = Line2D.LineCapMode.Round
        };
        line.AddPoint(a);
        line.AddPoint(b);
        return line;
    }
}
