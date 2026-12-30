using Godot;

namespace SpireDamageMeter;

/// <summary>
/// Pure built-in Godot 4 node composition for a single player row (NO Control subclassing,
/// so it works 100% reliably inside MegaDot 4.5 without Godot.NET.Sdk source generators).
///
/// Visual structure:
/// - Active-turn pulsing warm-gold left pip
/// - Rounded character portrait frame (colored ring border) + IconTexture + slot badge (1–4)
/// - Rounded dark recessed track + colored glowing bar fill + top glass sheen + hit flash
/// - Right-aligned damage number matching the bar color with smooth count-up animation
/// - Hover detection drives the panel's floating dark-gold glass Tooltip card
/// </summary>
internal sealed class MeterRow
{
    public const float RowHeight = 32f;
    private const float PortraitSize = 24f;
    private const float BarHeight = 12f;
    private const float ValueColumnWidth = 60f;
    private const float MinBarPx = 4f;

    public ulong NetId { get; }
    public Control Root { get; }
    public PlayerRowSnapshot Snapshot => _snapshot;

    private readonly Panel _hoverBg;
    private readonly StyleBoxFlat _hoverStyle;
    private readonly ColorRect _activePip;
    private readonly PanelContainer _portraitFrame;
    private readonly StyleBoxFlat _portraitStyle;
    private readonly TextureRect _portraitImg;
    private readonly Label _portraitInitial;
    private readonly PanelContainer _badgeBox;
    private readonly StyleBoxFlat _badgeStyle;
    private readonly Label _badgeLabel;
    private readonly Panel _trackPanel;
    private readonly Panel _fillPanel;
    private readonly StyleBoxFlat _fillStyle;
    private readonly Panel _sheenPanel;
    private readonly StyleBoxFlat _sheenStyle;
    private readonly Label _valueLabel;

    private PlayerRowSnapshot _snapshot;
    private float _rowWidth = 252f;
    private float _barMaxW = 140f;
    private float _barX = 39f;
    private float _targetY;
    private float _currentY;
    private bool _hasTargetY;

    private float _displayRatio;
    private float _targetRatio;
    private float _displayValue;
    private float _targetValue;
    private float _hitFlash;
    private float _hoverMix;
    private float _activeMix;
    private float _pulseTime;
    private int _lastHitVersion = -1;
    private bool _isHovered;
    private long _lastShownRounded = -1;

    private static readonly Color TrackBg = new(0.02f, 0.025f, 0.042f, 0.72f);
    private static readonly Color TrackBorder = new(1f, 1f, 1f, 0.08f);
    private static readonly Color PortraitBg = new(0.04f, 0.045f, 0.07f, 0.94f);
    private static readonly Color BadgeBg = new(0.05f, 0.055f, 0.08f, 0.98f);
    private static readonly Color ActiveGold = Color.FromHtml("#F2C96B");
    private static readonly Color TextShadow = new(0f, 0f, 0f, 0.80f);

    public MeterRow(ulong netId, Action<MeterRow>? onHoverEnter, Action<MeterRow>? onHoverExit)
    {
        NetId = netId;

        Root = new Control
        {
            Name = $"Row_{netId}",
            MouseFilter = Control.MouseFilterEnum.Stop,
            Size = new Vector2(_rowWidth, RowHeight),
            CustomMinimumSize = new Vector2(0f, RowHeight)
        };

        // Hover pill background
        _hoverStyle = CreateRoundedStyle(new Color(1f, 0.96f, 0.88f, 0f), Colors.Transparent, 7, 1);
        _hoverBg = new Panel
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(0f, 1f),
            Size = new Vector2(_rowWidth, RowHeight - 2f),
            Visible = false
        };
        _hoverBg.AddThemeStyleboxOverride("panel", _hoverStyle);
        Root.AddChild(_hoverBg);

        // Active-turn glowing left pip
        _activePip = new ColorRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = ColorHelper.WithAlpha(ActiveGold, 0f),
            Position = new Vector2(1f, (RowHeight - 14f) * 0.5f),
            Size = new Vector2(2.5f, 14f),
            Visible = false
        };
        Root.AddChild(_activePip);

        // Portrait frame with colored ring border
        float portraitX = 6f;
        float portraitY = (RowHeight - PortraitSize) * 0.5f;
        _portraitStyle = CreateRoundedStyle(PortraitBg, Colors.Gold, 6, 2);
        _portraitStyle.ContentMarginLeft = 2;
        _portraitStyle.ContentMarginRight = 2;
        _portraitStyle.ContentMarginTop = 2;
        _portraitStyle.ContentMarginBottom = 2;

        _portraitFrame = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(portraitX, portraitY),
            Size = new Vector2(PortraitSize, PortraitSize),
            CustomMinimumSize = new Vector2(PortraitSize, PortraitSize)
        };
        _portraitFrame.AddThemeStyleboxOverride("panel", _portraitStyle);
        Root.AddChild(_portraitFrame);

        _portraitImg = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _portraitFrame.AddChild(_portraitImg);

        _portraitInitial = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        Loc.ApplyFont(_portraitInitial, bold: true);
        _portraitInitial.AddThemeFontSizeOverride("font_size", 11);
        _portraitFrame.AddChild(_portraitInitial);

        // Tiny slot badge (1–4) bottom-right of portrait
        float badgeSize = 12f;
        _badgeStyle = CreateRoundedStyle(BadgeBg, Colors.Gold, 4, 1);
        _badgeBox = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(portraitX + PortraitSize - badgeSize + 3f, portraitY + PortraitSize - badgeSize + 2f),
            Size = new Vector2(badgeSize, badgeSize),
            CustomMinimumSize = new Vector2(badgeSize, badgeSize)
        };
        _badgeBox.AddThemeStyleboxOverride("panel", _badgeStyle);
        Root.AddChild(_badgeBox);

        _badgeLabel = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = "1",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Loc.ApplyFont(_badgeLabel, bold: true);
        _badgeLabel.AddThemeFontSizeOverride("font_size", 8);
        _badgeLabel.AddThemeColorOverride("font_color", Colors.White);
        _badgeLabel.AddThemeConstantOverride("line_spacing", 0);
        _badgeBox.AddChild(_badgeLabel);

        // Recessed bar track
        _barX = portraitX + PortraitSize + 9f;
        float barY = (RowHeight - BarHeight) * 0.5f;
        var trackStyle = CreateRoundedStyle(TrackBg, TrackBorder, 6, 1);
        _trackPanel = new Panel
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(_barX, barY),
            Size = new Vector2(_barMaxW, BarHeight)
        };
        _trackPanel.AddThemeStyleboxOverride("panel", trackStyle);
        Root.AddChild(_trackPanel);

        // Colored glowing fill capsule
        _fillStyle = CreateRoundedStyle(Colors.Gold, Colors.Transparent, 6, 0);
        _fillPanel = new Panel
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = Vector2.Zero,
            Size = new Vector2(0f, BarHeight),
            Visible = false
        };
        _fillPanel.AddThemeStyleboxOverride("panel", _fillStyle);
        _trackPanel.AddChild(_fillPanel);

        // Subtle glass sheen along top of bar
        _sheenStyle = CreateRoundedStyle(new Color(1f, 1f, 1f, 0.24f), Colors.Transparent, 2, 0);
        _sheenPanel = new Panel
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(3f, 1.5f),
            Size = new Vector2(0f, 3f),
            Visible = false
        };
        _sheenPanel.AddThemeStyleboxOverride("panel", _sheenStyle);
        _fillPanel.AddChild(_sheenPanel);

        // Right-aligned tabular value label in matching accent color
        _valueLabel = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = "0",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Position = new Vector2(_rowWidth - ValueColumnWidth - 6f, 0f),
            Size = new Vector2(ValueColumnWidth, RowHeight)
        };
        Loc.ApplyFont(_valueLabel, bold: true);
        _valueLabel.AddThemeFontSizeOverride("font_size", 13);
        _valueLabel.AddThemeColorOverride("font_shadow_color", TextShadow);
        _valueLabel.AddThemeConstantOverride("shadow_offset_x", 1);
        _valueLabel.AddThemeConstantOverride("shadow_offset_y", 1);
        Root.AddChild(_valueLabel);

        Root.MouseEntered += () =>
        {
            _isHovered = true;
            onHoverEnter?.Invoke(this);
        };
        Root.MouseExited += () =>
        {
            _isHovered = false;
            onHoverExit?.Invoke(this);
        };
    }

    public void SetWidth(float width)
    {
        width = Mathf.Max(180f, width);
        if (Mathf.Abs(width - _rowWidth) < 0.5f) return;

        _rowWidth = width;
        Root.Size = new Vector2(_rowWidth, RowHeight);
        _hoverBg.Size = new Vector2(_rowWidth, RowHeight - 2f);

        float valueRight = _rowWidth - 6f;
        float barRight = valueRight - ValueColumnWidth - 6f;
        _barMaxW = Mathf.Max(20f, barRight - _barX);
        _trackPanel.Size = new Vector2(_barMaxW, BarHeight);
        _valueLabel.Position = new Vector2(valueRight - ValueColumnWidth, 0f);
        _valueLabel.Size = new Vector2(ValueColumnWidth, RowHeight);

        UpdateBarVisual();
    }

    public void RefreshLocaleFont()
    {
        Loc.ApplyFont(_portraitInitial, bold: true);
        Loc.ApplyFont(_badgeLabel, bold: true);
        Loc.ApplyFont(_valueLabel, bold: true);
    }

    public void ApplySnapshot(PlayerRowSnapshot snapshot, int rankIndex, float rowPitch, bool snapImmediately)
    {
        bool hitChanged = _lastHitVersion >= 0 && snapshot.HitVersion != _lastHitVersion && snapshot.Value > _targetValue;
        _lastHitVersion = snapshot.HitVersion;
        _snapshot = snapshot;

        // Portrait / fallback initial
        if (snapshot.Portrait != null)
        {
            if (_portraitImg.Texture != snapshot.Portrait)
                _portraitImg.Texture = snapshot.Portrait;
            _portraitImg.Visible = true;
            _portraitInitial.Visible = false;
        }
        else
        {
            _portraitImg.Visible = false;
            _portraitInitial.Visible = true;
            _portraitInitial.Text = GetInitial(snapshot.CharacterName, snapshot.DisplayName);
            _portraitInitial.AddThemeColorOverride("font_color", ColorHelper.Brighten(snapshot.AccentColor, 0.25f));
        }

        _badgeLabel.Text = (snapshot.SlotIndex + 1).ToString();
        _badgeStyle.BorderColor = ColorHelper.WithAlpha(snapshot.AccentColor, 0.94f);

        _targetRatio = snapshot.Value <= 0 || snapshot.MaxValue <= 0
            ? 0f
            : Mathf.Clamp((float)snapshot.Value / snapshot.MaxValue, 0f, 1f);
        _targetValue = snapshot.Value;
        _targetY = rankIndex * rowPitch;

        if (snapImmediately || !_hasTargetY)
        {
            _hasTargetY = true;
            _currentY = _targetY;
            _displayRatio = _targetRatio;
            _displayValue = _targetValue;
            Root.Position = new Vector2(0f, _currentY);
            _activeMix = snapshot.IsActiveTurn ? 1f : 0f;
            _hitFlash = 0f;
            UpdateVisuals();
        }
        else if (hitChanged)
        {
            _hitFlash = 1f;
        }
    }

    public void Tick(float dt)
    {
        float posAlpha = 1f - Mathf.Exp(-12f * dt);
        float barAlpha = 1f - Mathf.Exp(-13f * dt);
        float valAlpha = 1f - Mathf.Exp(-13f * dt);
        float uiAlpha = 1f - Mathf.Exp(-14f * dt);

        if (_hasTargetY)
        {
            if (Mathf.Abs(_targetY - _currentY) > 0.15f)
                _currentY = Mathf.Lerp(_currentY, _targetY, posAlpha);
            else
                _currentY = _targetY;
            Root.Position = new Vector2(0f, _currentY);
        }

        if (Mathf.Abs(_targetRatio - _displayRatio) > 0.0008f)
            _displayRatio = Mathf.Lerp(_displayRatio, _targetRatio, barAlpha);
        else
            _displayRatio = _targetRatio;

        if (Mathf.Abs(_targetValue - _displayValue) > 0.35f)
            _displayValue = Mathf.Lerp(_displayValue, _targetValue, valAlpha);
        else
            _displayValue = _targetValue;

        if (_hitFlash > 0.005f)
            _hitFlash = Mathf.Max(0f, _hitFlash - dt * 2.5f);

        float hoverTarget = _isHovered ? 1f : 0f;
        if (Mathf.Abs(hoverTarget - _hoverMix) > 0.005f)
            _hoverMix = Mathf.Lerp(_hoverMix, hoverTarget, uiAlpha);
        else
            _hoverMix = hoverTarget;

        float activeTarget = _snapshot.IsActiveTurn ? 1f : 0f;
        if (Mathf.Abs(activeTarget - _activeMix) > 0.005f)
            _activeMix = Mathf.Lerp(_activeMix, activeTarget, uiAlpha);
        else
            _activeMix = activeTarget;

        if (_activeMix > 0.02f)
            _pulseTime += dt * 3.6f;

        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        Color accent = _snapshot.AccentColor;

        // Hover pill
        if (_hoverMix > 0.01f)
        {
            _hoverBg.Visible = true;
            _hoverStyle.BgColor = new Color(1f, 0.96f, 0.88f, 0.055f * _hoverMix);
            _hoverStyle.BorderColor = ColorHelper.WithAlpha(accent, 0.28f * _hoverMix);
        }
        else
        {
            _hoverBg.Visible = false;
        }

        // Active-turn pip
        if (_activeMix > 0.02f)
        {
            float pulse = 0.62f + 0.38f * Mathf.Sin(_pulseTime);
            _activePip.Visible = true;
            _activePip.Color = ColorHelper.WithAlpha(ActiveGold, 0.90f * _activeMix * pulse);
        }
        else
        {
            _activePip.Visible = false;
        }

        // Portrait ring brightness
        _portraitStyle.BorderColor = ColorHelper.Brighten(accent, 0.14f * _hoverMix + 0.28f * _hitFlash);

        UpdateBarVisual();

        // Value text
        long rounded = (long)Mathf.Round(_displayValue);
        if (rounded < 0) rounded = 0;
        if (rounded != _lastShownRounded)
        {
            _lastShownRounded = rounded;
            string txt = Loc.FormatNumber(rounded);
            _valueLabel.Text = txt;
            _valueLabel.AddThemeFontSizeOverride("font_size", txt.Length >= 7 ? 11 : 13);
        }

        Color numColor = rounded == 0
            ? new Color(0.72f, 0.72f, 0.76f, 0.56f)
            : ColorHelper.Brighten(accent, 0.16f + 0.38f * _hitFlash);
        _valueLabel.AddThemeColorOverride("font_color", numColor);
    }

    private void UpdateBarVisual()
    {
        Color accent = _snapshot.AccentColor;
        float fillW = 0f;
        if (_targetValue > 0f || _displayRatio > 0.002f)
        {
            fillW = Mathf.Clamp(_displayRatio * _barMaxW, _targetValue > 0f ? MinBarPx : 0f, _barMaxW);
        }

        if (fillW >= 1f)
        {
            _fillPanel.Visible = true;
            _fillPanel.Size = new Vector2(fillW, BarHeight);
            Color fillColor = ColorHelper.Brighten(accent, 0.32f * _hitFlash + 0.08f * _hoverMix);
            _fillStyle.BgColor = ColorHelper.WithAlpha(fillColor, 0.92f);
            _fillStyle.ShadowColor = ColorHelper.WithAlpha(accent, 0.22f + 0.38f * _hitFlash);
            _fillStyle.ShadowSize = _hitFlash > 0.05f ? 6 : 2;

            if (fillW > 8f)
            {
                _sheenPanel.Visible = true;
                _sheenPanel.Size = new Vector2(fillW - 6f, 3f);
                _sheenStyle.BgColor = new Color(1f, 1f, 1f, 0.22f + 0.22f * _hitFlash);
            }
            else
            {
                _sheenPanel.Visible = false;
            }
        }
        else
        {
            _fillPanel.Visible = false;
            _sheenPanel.Visible = false;
        }
    }

    private static StyleBoxFlat CreateRoundedStyle(Color bg, Color border, int radius, int borderWidth) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius
    };

    private static string GetInitial(string charName, string displayName)
    {
        string source = !string.IsNullOrWhiteSpace(charName) ? charName : displayName;
        if (string.IsNullOrWhiteSpace(source)) return "?";
        return source.Trim()[0].ToString().ToUpperInvariant();
    }
}
