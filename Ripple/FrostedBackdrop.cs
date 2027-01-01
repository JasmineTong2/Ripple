using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Ripple;

/// <summary>
/// A click-through window that draws only the glass pill: shadow, message halo, blur, tint, sheen, inner glow and bright rim.
/// It is separate from the WPF window because WPF cannot blur what is behind it, and the DWM's
/// built-in acrylic only supports small system corners.
/// All sizes passed in are physical pixels.
/// </summary>
internal sealed unsafe class FrostedBackdrop : IDisposable
{
    private static nint _dispatcherQueue; // must live as long as the thread uses composition

    private readonly Compositor _compositor;
    private readonly DesktopWindowTarget _target;
    private readonly ContainerVisual _root;
    private readonly CompositionRoundedRectangleGeometry _fillGeometry;
    private readonly List<CompositionRoundedRectangleGeometry> _shadows = [], _halos = [];
    private readonly ShapeVisual _shadow, _halo, _haloEdge;
    private readonly CompositionPropertySet _flow;
    private readonly List<(ShapeVisual Layer, CompositionPropertySet State)> _ripples = [];
    private readonly List<(CompositionLinearGradientBrush Brush, byte Alpha)> _flowBrushes = [];
    private HaloLook? _look;
    private double _glassDensity = 0.5, _lightLevel = 0.5; // 0 to 1, where 0.5 is as designed
    private bool _lightBackground;
    private Color[] _shownColors = HaloLook.Default;
    private bool _disposed;
    private readonly CompositionColorGradientStop _tintTop, _tintBottom;
    private readonly CompositionRadialGradientBrush _sheen;
    private readonly List<Ring> _rings = [];

    /// <summary>A stroke that follows the pill's outline, inset from the edge.</summary>
    private sealed record Ring(CompositionSpriteShape Shape, CompositionRoundedRectangleGeometry Geometry, float Inset, float Thickness);

    private const int ShadowSteps = 16, HaloSteps = 20;

    private const float RippleStrength = 0.5f;
    private const float RippleReach = 30; // how far a ripple travels, in unscaled pixels
    private const int RippleCount = 2;


    // Where the light rests when the mouse is away, relative to the pill.
    private static readonly Vector2 SheenRest = new(0.3f, -0.15f);

    public nint Hwnd { get; }

    public FrostedBackdrop()
    {
        if (_dispatcherQueue == 0)
        {
            var options = new Native.DispatcherQueueOptions
            {
                Size = sizeof(Native.DispatcherQueueOptions),
                ThreadType = 2,    // current thread
                ApartmentType = 0, // WPF already initialised COM
            };
            Marshal.ThrowExceptionForHR(Native.CreateDispatcherQueueController(options, out _dispatcherQueue));
        }

        Hwnd = Native.CreateWindowEx(
            Native.WS_EX_TOPMOST | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW |
            Native.WS_EX_NOACTIVATE | Native.WS_EX_NOREDIRECTIONBITMAP,
            "Static", "Ripple backdrop", Native.WS_POPUP, 0, 0, 1, 1, 0, 0, 0, 0);
        if (Hwnd == 0) throw new Win32Exception();
        Native.SetLayeredWindowAttributes(Hwnd, 0, 255, 2);

        // Without this the host backdrop brush renders nothing in a desktop window.
        Marshal.ThrowExceptionForHR(
            Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_USE_HOSTBACKDROPBRUSH, 1, sizeof(int)));

        _compositor = new Compositor();
        _target = CreateTarget(_compositor, Hwnd);
        _root = _compositor.CreateContainerVisual();
        _root.RelativeSizeAdjustment = Vector2.One;
        _target.Root = _root;

        _fillGeometry = _compositor.CreateRoundedRectangleGeometry();

        // The shadow is a stack of faint, ever larger pills; the blur layer covers their inside. Do not use a
        // composition DropShadow here: next to a host backdrop brush, every partial redraw makes the DWM drop
        // the shadow and flash square corners.
        _shadow = CreateLayer();
        for (int i = 0; i < ShadowSteps; i++)
        {
            var geometry = _compositor.CreateRoundedRectangleGeometry();
            var shape = _compositor.CreateSpriteShape(geometry);
            shape.FillBrush = _compositor.CreateColorBrush(Color.FromArgb(5, 0, 0, 0));
            _shadow.Shapes.Add(shape);
            _shadows.Add(geometry);
        }
        _root.Children.InsertAtTop(_shadow);

        // The halo is built like the shadow, for the same reason: a stack of faint pills, denser near the edge.
        _flow = _compositor.CreatePropertySet();
        _flow.InsertScalar("Angle", 0);
        _halo = CreateLayer();
        for (int i = 0; i < HaloSteps; i++)
        {
            float near = 1 - (float)i / HaloSteps;
            var geometry = _compositor.CreateRoundedRectangleGeometry();
            var shape = _compositor.CreateSpriteShape(geometry);
            shape.FillBrush = CreateFlowBrush((byte)(3 + 24 * near * near));
            _halo.Shapes.Add(shape);
            _halos.Add(geometry);
        }
        _halo.Opacity = 0;
        _root.Children.InsertAtTop(_halo);
        for (int i = 0; i < RippleCount; i++) AddRipple();

        var blur = _compositor.CreateSpriteVisual();
        blur.RelativeSizeAdjustment = Vector2.One;
        blur.Brush = _compositor.CreateHostBackdropBrush();
        blur.Clip = _compositor.CreateGeometricClip(_fillGeometry);
        _root.Children.InsertAtTop(blur);

        var glass = CreateLayer();

        // Thin tint, a little denser at the bottom, as if the glass had volume.
        var tintBrush = _compositor.CreateLinearGradientBrush();
        tintBrush.StartPoint = Vector2.Zero;
        tintBrush.EndPoint = Vector2.UnitY;
        tintBrush.ColorStops.Add(_tintTop = _compositor.CreateColorGradientStop(0, default));
        tintBrush.ColorStops.Add(_tintBottom = _compositor.CreateColorGradientStop(1, default));
        AddFill(glass, tintBrush);

        // A soft pool of light that drifts toward the mouse.
        _sheen = _compositor.CreateRadialGradientBrush();
        _sheen.EllipseCenter = SheenRest;
        _sheen.EllipseRadius = new Vector2(0.62f, 1.0f);
        AddStops(_sheen, (0, 0x42), (0.45f, 0x18), (1, 0));
        AddFill(glass, _sheen);

        // Inner glow: stacked strokes fading inward suggest a rounded, light-catching edge.
        const int glowRings = 7;
        for (int i = 0; i < glowRings; i++)
        {
            float fade = 1 - (float)i / glowRings;
            var glow = CreateRimBrush((byte)(46 * fade * fade), (byte)(8 * fade), (byte)(34 * fade * fade));
            AddRing(glass, glow, 1 + i, 1.4f);
        }

        // Bright rim: strongest at the top-left and bottom-right, nearly gone in between.
        AddRing(glass, CreateRimBrush(0xE6, 0x2E, 0xA0), 0, 1.1f);

        _root.Children.InsertAtTop(glass);

        // The halo's bright line on the rim, bleeding a little into the glass.
        _haloEdge = CreateLayer();
        for (int i = 0; i < 6; i++) AddRing(_haloEdge, CreateFlowBrush((byte)(70 * (1 - i / 6f) * (1 - i / 6f))), 1 + i, 1.5f);
        AddRing(_haloEdge, CreateFlowBrush(0xF0), 0, 1.6f);
        _haloEdge.Opacity = 0;
        _root.Children.InsertAtTop(_haloEdge);
        SetTheme(lightBackground: false, animate: false);
    }

    private ShapeVisual CreateLayer()
    {
        var layer = _compositor.CreateShapeVisual();
        layer.RelativeSizeAdjustment = Vector2.One;
        return layer;
    }

    private void AddFill(ShapeVisual layer, CompositionBrush brush)
    {
        var shape = _compositor.CreateSpriteShape(_fillGeometry);
        shape.FillBrush = brush;
        layer.Shapes.Add(shape);
    }

    private void AddRing(ShapeVisual layer, CompositionBrush brush, float inset, float thickness)
    {
        var geometry = _compositor.CreateRoundedRectangleGeometry();
        var shape = _compositor.CreateSpriteShape(geometry);
        shape.StrokeBrush = brush;
        layer.Shapes.Add(shape);
        _rings.Add(new Ring(shape, geometry, inset, thickness));
    }

    /// <summary>A gradient across the pill whose direction turns with _flow, so its colours travel around the edge.</summary>
    private CompositionLinearGradientBrush CreateFlowBrush(byte alpha)
    {
        var brush = _compositor.CreateLinearGradientBrush();
        var colors = HaloLook.Default;
        for (int i = 0; i < colors.Length; i++)
            brush.ColorStops.Add(_compositor.CreateColorGradientStop((float)i / (colors.Length - 1), WithAlpha(colors[i], alpha)));
        _flowBrushes.Add((brush, alpha));
        Follow("StartPoint", "Vector2(0.5 - 0.55 * Cos(flow.Angle), 0.5 - 0.55 * Sin(flow.Angle))");
        Follow("EndPoint", "Vector2(0.5 + 0.55 * Cos(flow.Angle), 0.5 + 0.55 * Sin(flow.Angle))");
        return brush;

        void Follow(string property, string expression)
        {
            var animation = _compositor.CreateExpressionAnimation(expression);
            animation.SetReferenceParameter("flow", _flow);
            brush.StartAnimation(property, animation);
        }
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    /// <summary>A soft ring that travels outward from the pill's edge as its "Progress" goes from 0 to 1.</summary>
    private void AddRipple()
    {
        var state = _compositor.CreatePropertySet();
        state.InsertScalar("Progress", 0);
        state.InsertScalar("Reach", 0);
        var layer = CreateLayer();
        const int strokes = 9; // side by side, strongest in the middle, so the ring has no hard edge
        for (int i = 0; i < strokes; i++)
        {
            float across = (i - (strokes - 1) / 2f) / (strokes / 2f); // -1 to 1
            float strength = MathF.Pow(MathF.Cos(across * MathF.PI / 2), 2);
            var geometry = _compositor.CreateRoundedRectangleGeometry();
            var shape = _compositor.CreateSpriteShape(geometry);
            shape.StrokeBrush = CreateFlowBrush((byte)(120 * strength));
            shape.StrokeThickness = 1.6f;
            layer.Shapes.Add(shape);

            // Follows the pill, which is still springing open while the ripple leaves it.
            string outset = $"(state.Progress * state.Reach + {(across * 5).ToString(CultureInfo.InvariantCulture)})";
            Follow("Offset", $"pill.Offset - Vector2({outset}, {outset})");
            Follow("Size", $"pill.Size + Vector2({outset} * 2, {outset} * 2)");
            Follow("CornerRadius", $"pill.CornerRadius + Vector2({outset}, {outset})");

            void Follow(string property, string expression)
            {
                var animation = _compositor.CreateExpressionAnimation(expression);
                animation.SetReferenceParameter("pill", _fillGeometry);
                animation.SetReferenceParameter("state", state);
                geometry.StartAnimation(property, animation);
            }
        }
        layer.Opacity = 0;
        _root.Children.InsertAtTop(layer);
        _ripples.Add((layer, state));
    }

    /// <summary>The user's choice of glass and light; see <see cref="Settings"/>.</summary>
    public void SetLevels(double glassDensity, double lightLevel)
    {
        if (glassDensity != _glassDensity)
        {
            _glassDensity = glassDensity;
            SetTheme(_lightBackground);
        }
        if (lightLevel != _lightLevel)
        {
            _lightLevel = lightLevel;
            if (_look != null) Shine(_look);
        }
    }

    /// <summary>Lets the light around the pill rise, change smoothly into another look, or (null) sink away.</summary>
    public void SetHalo(HaloLook? look)
    {
        if (_disposed || look == _look) return;
        var previous = _look;
        _look = look;
        var calm = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.37f, 0), new Vector2(0.63f, 1));
        if (look == null)
        {
            var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            FadeTo(_halo, 0);
            FadeTo(_haloEdge, 0);
            FadeTo(_shadow, 1);
            batch.End();
            batch.Completed += (_, _) => { if (_look == null && !_disposed) _flow.StopAnimation("Angle"); };
            return;
        }

        if (previous?.TurnSeconds != look.TurnSeconds)
        {
            // Goes on from the present angle, so a change of speed does not make the colours jump.
            var turn = _compositor.CreateScalarKeyFrameAnimation();
            turn.InsertExpressionKeyFrame(0, "this.StartingValue");
            turn.InsertExpressionKeyFrame(1, "this.StartingValue + 6.2831853", _compositor.CreateLinearEasingFunction());
            turn.Duration = TimeSpan.FromSeconds(look.TurnSeconds);
            turn.IterationBehavior = AnimationIterationBehavior.Forever;
            _flow.StartAnimation("Angle", turn);
        }
        if (_shownColors != look.Colors) ShowColors(look.Colors, animate: previous != null);
        if (look.Ripple && _lightLevel > 0)
            for (int i = 0; i < _ripples.Count; i++) StartRipple(i);
        Shine(look);
        FadeTo(_shadow, 0.4f); // grey under the colours would make them look dirty

        void ShowColors(Color[] colors, bool animate)
        {
            _shownColors = colors;
            foreach (var (brush, alpha) in _flowBrushes)
                for (int i = 0; i < colors.Length; i++)
                {
                    // Always through an animation: a plain value would be ignored while an earlier one still holds.
                    var animation = _compositor.CreateColorKeyFrameAnimation();
                    animation.InsertKeyFrame(1, WithAlpha(colors[i], alpha), calm);
                    animation.Duration = TimeSpan.FromMilliseconds(animate ? 1200 : 1);
                    brush.ColorStops[i].StartAnimation("Color", animation);
                }
        }

        void FadeTo(Visual layer, float opacity)
        {
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(1, opacity, calm);
            animation.Duration = TimeSpan.FromMilliseconds(900);
            layer.StartAnimation("Opacity", animation);
        }
    }

    /// <summary>A single ripple, as from something dropped onto the pill.</summary>
    public void Drop()
    {
        if (!_disposed && _lightLevel > 0) StartRipple(0);
    }

    /// <summary>Brings the light to a look's strength, scaled by the user's choice.</summary>
    private void Shine(HaloLook look)
    {
        var calm = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.37f, 0), new Vector2(0.63f, 1));
        Rise(_halo, look.Strength);
        Rise(_haloEdge, look.EdgeStrength);

        void Rise(Visual layer, float strength)
        {
            strength = Math.Min(strength * (float)_lightLevel * 2, 1);
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(0.14f, strength, calm);
            animation.InsertKeyFrame(0.57f, strength * 0.78f, calm); // one slow breath
            animation.InsertKeyFrame(1, strength, calm);
            animation.Duration = TimeSpan.FromSeconds(8);
            animation.DelayTime = TimeSpan.FromMilliseconds(200);
            layer.StartAnimation("Opacity", animation);
        }
    }

    private void StartRipple(int index)
    {
        var (layer, state) = _ripples[index];
        var duration = TimeSpan.FromSeconds(2.1);
        var delay = TimeSpan.FromMilliseconds(120 + 420 * index);

        // Quick at first, then slowing down, as on water.
        var travel = _compositor.CreateScalarKeyFrameAnimation();
        travel.InsertKeyFrame(0, 0);
        travel.InsertKeyFrame(1, 1, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 0.6f), new Vector2(0.4f, 1)));
        travel.Duration = duration;
        travel.DelayTime = delay;
        state.StartAnimation("Progress", travel);

        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(0.12f, RippleStrength / (index + 1)); // each ripple is weaker than the one before
        fade.InsertKeyFrame(1, 0, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0.3f), new Vector2(0.6f, 1)));
        fade.Duration = duration;
        fade.DelayTime = delay;
        layer.StartAnimation("Opacity", fade);
    }

    private CompositionLinearGradientBrush CreateRimBrush(byte start, byte middle, byte end)
    {
        var brush = _compositor.CreateLinearGradientBrush();
        brush.StartPoint = new Vector2(0.1f, 0);
        brush.EndPoint = new Vector2(0.9f, 1);
        AddStops(brush, (0, start), (0.5f, middle), (1, end));
        return brush;
    }

    private void AddStops(CompositionGradientBrush brush, params (float Offset, byte Alpha)[] stops)
    {
        foreach (var (offset, alpha) in stops)
            brush.ColorStops.Add(_compositor.CreateColorGradientStop(offset, Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)));
    }

    /// <summary>Milky glass on light backgrounds, smoky glass on dark ones; the caller switches the ink to match.</summary>
    public void SetTheme(bool lightBackground, bool animate = true)
    {
        _lightBackground = lightBackground;
        Set(_tintTop, lightBackground ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x38, 0x18, 0x1A, 0x22));
        Set(_tintBottom, lightBackground ? Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x66, 0x0C, 0x0E, 0x16));

        void Set(CompositionColorGradientStop stop, Color color)
        {
            // From a third of the designed tint to nearly twice as much.
            color.A = (byte)Math.Min(color.A * (0.3 + 1.4 * _glassDensity), 255);
            if (!animate) { stop.Color = color; return; }
            var animation = _compositor.CreateColorKeyFrameAnimation();
            animation.InsertKeyFrame(1, color);
            animation.Duration = TimeSpan.FromMilliseconds(350);
            stop.StartAnimation("Color", animation);
        }
    }

    /// <summary>Moves the light toward a point given relative to the pill, or back to rest.</summary>
    public void MoveLight(Vector2? point)
    {
        if (_disposed) return; // WPF still reports the mouse leaving while the window closes
        var animation = _compositor.CreateVector2KeyFrameAnimation();
        animation.InsertKeyFrame(1, point is { } p ? new Vector2(p.X, p.Y * 0.5f - 0.15f) : SheenRest);
        animation.Duration = TimeSpan.FromMilliseconds(point == null ? 600 : 220);
        _sheen.StartAnimation("EllipseCenter", animation);
    }

    public void Place(int x, int y, int width, int height) =>
        Native.SetWindowPos(Hwnd, -1, x, y, width, height, Native.SWP_NOACTIVATE);

    public void SetPill(float x, float y, float width, float height, float radius, float scale)
    {
        Outline(_fillGeometry, 0);
        for (int i = 0; i < ShadowSteps; i++)
            Outline(_shadows[i], (3 - i) * scale, 4 * scale); // from slightly smaller than the pill to well outside it
        foreach (var ripple in _ripples) ripple.State.InsertScalar("Reach", RippleReach * scale);
        for (int i = 0; i < HaloSteps; i++) Outline(_halos[i], -1.1f * i * scale);
        foreach (var ring in _rings)
        {
            ring.Shape.StrokeThickness = ring.Thickness * scale;
            Outline(ring.Geometry, (ring.Inset + ring.Thickness / 2) * scale); // keeps the stroke inside the pill
        }

        void Outline(CompositionRoundedRectangleGeometry geometry, float inset, float down = 0)
        {
            geometry.Offset = new Vector2(x + inset, y + inset + down);
            geometry.Size = new Vector2(width - inset * 2, height - inset * 2);
            geometry.CornerRadius = new Vector2(Math.Max(radius - inset, 0));
        }
    }

    private static DesktopWindowTarget CreateTarget(Compositor compositor, nint hwnd)
    {
        // ICompositorDesktopInterop::CreateDesktopWindowTarget is the first method after IUnknown.
        var iid = new Guid("29E691FA-4567-4DCA-B319-D0F207EB6807");
        nint unknown = ((IWinRTObject)compositor).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out nint interop));
        try
        {
            nint result;
            var create = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)(*(nint**)interop)[3];
            Marshal.ThrowExceptionForHR(create(interop, hwnd, 0, &result));
            try { return DesktopWindowTarget.FromAbi(result); }
            finally { Marshal.Release(result); }
        }
        finally { Marshal.Release(interop); }
    }

    public void Dispose()
    {
        _disposed = true;
        _target.Dispose();
        _compositor.Dispose();
        Native.DestroyWindow(Hwnd);
    }
}
