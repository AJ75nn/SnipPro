using System.Windows;
using System.Windows.Media.Animation;

namespace SnipPro;

/// <summary>How things move. The times are in milliseconds and all in one place, so they stay in tune.</summary>
static class Motion
{
    public const double Appear = 230, PointAt = 180, Leave = 160, Vanish = 150, Tools = 80, Message = 1200;

    /// <summary>Fast at first, for what answers the pointer.</summary>
    public static readonly IEasingFunction Quick = new QuarticEase { EasingMode = EasingMode.EaseOut };
    /// <summary>Faster and faster, for what is closed.</summary>
    public static readonly IEasingFunction Away = new CubicEase { EasingMode = EasingMode.EaseIn };
    /// <summary>For what comes into view: it goes a little too far and settles.</summary>
    public static readonly Spring Lively = new(0.7);
    /// <summary>For what goes back to its place.</summary>
    public static readonly Spring Calm = new(0.86);

    /// <summary>How long a card that nobody points at is there, and how long it then takes to fade away. The self-check has less patience.</summary>
    internal static double Rest = 2000, Fade = 2000;

    /// <summary>Set by the self-check, which draws no frames.</summary>
    internal static bool? Forced;

    /// <summary>False when the user has switched animations off in Windows. Everything is then at its end at once.</summary>
    static bool? reduced;
    internal static bool Reduced
    {
        get => reduced ??= Microsoft.Win32.Registry.GetValue(Lang.SettingsKey, "ReduceMotion", null) is 1;
        set
        {
            Microsoft.Win32.Registry.SetValue(Lang.SettingsKey, "ReduceMotion", value ? 1 : 0);
            reduced = value;
        }
    }
    public static bool On => Forced ?? (!Reduced && SystemParameters.ClientAreaAnimation);

    /// <summary>Changes a value over time. It starts from what is on screen now unless told otherwise, so it can turn round halfway.</summary>
    /// <param name="done">It may come even after another movement of the same value took over, so it has to look whether it is still wanted.</param>
    public static void Run<T>(T target, DependencyProperty property, double to, double time, IEasingFunction? ease = null, double? from = null, Action? done = null) where T : DependencyObject, IAnimatable
    {
        double start = from ?? (double)target.GetValue(property);
        target.SetValue(property, to);
        if (!On)
        {
            target.BeginAnimation(property, null);
            done?.Invoke();
            return;
        }
        // It lets go at the end, so the value can be set in the normal way afterwards.
        var way = new DoubleAnimation(start, to, TimeSpan.FromMilliseconds(time)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        if (done != null) way.Completed += (_, _) => done();
        target.BeginAnimation(property, way);
    }

    /// <summary>The same with a spring, which brings its own time.</summary>
    public static void Run<T>(T target, DependencyProperty property, double to, Spring spring, double? from = null, Action? done = null) where T : DependencyObject, IAnimatable =>
        Run(target, property, to, Spring.Time, spring, from, done);
}

/// <summary>A weight on a spring. The curves of WPF only slow down or bounce.</summary>
/// <param name="damping">1 stops without going too far, less goes further.</param>
sealed class Spring : EasingFunctionBase
{
    /// <summary>By then it stands still, whatever the damping.</summary>
    public const double Time = 500;
    /// <summary>Seconds one swing would take without damping.</summary>
    const double Swing = 0.35;

    readonly double damping;

    public Spring(double damping)
    {
        this.damping = damping;
        // The base class would turn the curve round.
        EasingMode = EasingMode.EaseIn;
    }

    protected override Freezable CreateInstanceCore() => new Spring(damping);

    protected override double EaseInCore(double part)
    {
        if (part >= 1) return 1;
        double pull = 2 * Math.PI / Swing, turn = pull * Math.Sqrt(1 - damping * damping), at = part * Time / 1000;
        return 1 - Math.Exp(-damping * pull * at) * (Math.Cos(turn * at) + damping * pull / turn * Math.Sin(turn * at));
    }
}
