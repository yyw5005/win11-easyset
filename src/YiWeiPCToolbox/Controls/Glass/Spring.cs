using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 阻尼弹簧（自写，原创实现）。
/// 物理模型：x'' = -ω²(x - 目标) - 2ζω·x'，ζ（阻尼比）取 0.4~0.7 时有一点回弹又能很快停稳。
/// 只在交互时运行：有弹簧在动时才订阅 CompositionTarget.Rendering，全部停稳后立即退订，静止时零开销。
/// 中途换目标时保留当前速度（被打断的动画不会「跳」）。系统关闭「动画效果」或界面效果为「简洁」时直接跳到终点。
/// </summary>
public sealed class Spring
{
    private readonly Action<double> _apply;
    private double _x, _v, _target;
    private bool _running;

    /// <summary>阻尼比 ζ。</summary>
    public double Damping { get; set; }
    /// <summary>无阻尼周期（秒），越小越快。</summary>
    public double Period { get; set; }
    /// <summary>停稳判定阈值（与数值单位相同）。</summary>
    public double Epsilon { get; set; } = 0.01;

    public double Value => _x;
    public double Velocity => _v;
    public double Target => _target;
    public bool IsMoving => _running;

    /// <summary>每一帧（包括最后停稳那一帧）之后调用。</summary>
    public event Action? Ticked;
    /// <summary>停稳时调用。</summary>
    public event Action? Settled;

    public Spring(double initial, Action<double> apply, double damping = 0.6, double period = 0.36)
    {
        _x = _target = initial;
        _apply = apply;
        Damping = damping;
        Period = period;
    }

    /// <summary>瞬间跳到某个值（不动画）。</summary>
    public void Snap(double value)
    {
        _x = _target = value;
        _v = 0;
        Stop();
        _apply(_x);
        Ticked?.Invoke();
    }

    /// <summary>以弹簧运动到目标值。</summary>
    public void To(double target, bool animate = true)
    {
        _target = target;
        if (!animate || !GlassFx.MotionOn)
        {
            Snap(target);
            return;
        }
        if (Math.Abs(_x - target) < Epsilon && Math.Abs(_v) < Epsilon * 10) { Snap(target); return; }
        if (!_running) { _running = true; SpringClock.Add(this); }
    }

    /// <summary>给一个初速度（例如按下时的「挤压」）。</summary>
    public void Kick(double velocity)
    {
        if (!GlassFx.MotionOn) return;
        _v += velocity;
        if (!_running) { _running = true; SpringClock.Add(this); }
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        SpringClock.Remove(this);
    }

    /// <summary>推进 dt 秒；返回 false 表示已停稳。</summary>
    internal bool Step(double dt)
    {
        var w = 2 * Math.PI / Math.Max(0.05, Period);
        var k = w * w;
        var c = 2 * Damping * w;
        // 半隐式欧拉，分 4 个子步，保证 30fps 掉帧时也稳定
        const int sub = 4;
        var h = dt / sub;
        for (var i = 0; i < sub; i++)
        {
            var a = -k * (_x - _target) - c * _v;
            _v += a * h;
            _x += _v * h;
        }
        if (Math.Abs(_x - _target) < Epsilon && Math.Abs(_v) < Epsilon * 10)
        {
            _x = _target;
            _v = 0;
            _apply(_x);
            Ticked?.Invoke();
            _running = false;
            Settled?.Invoke();
            return false;
        }
        _apply(_x);
        Ticked?.Invoke();
        return true;
    }

    /// <summary>所有弹簧共用一个帧时钟：有弹簧在动才挂 Rendering 事件。</summary>
    private static class SpringClock
    {
        private static readonly List<Spring> Active = new();
        private static TimeSpan _last;
        private static bool _hooked;

        public static void Add(Spring s)
        {
            if (!Active.Contains(s)) Active.Add(s);
            if (_hooked) return;
            _hooked = true;
            _last = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }

        public static void Remove(Spring s)
        {
            Active.Remove(s);
            if (Active.Count == 0) Unhook();
        }

        private static void Unhook()
        {
            if (!_hooked) return;
            _hooked = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private static void OnRendering(object? sender, EventArgs e)
        {
            var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.FromTicks(DateTime.Now.Ticks);
            double dt;
            if (_last == TimeSpan.Zero) dt = 1.0 / 60;
            else if (now == _last) return; // 同一帧可能触发多次 Rendering，只算一次
            else dt = Math.Clamp((now - _last).TotalSeconds, 1.0 / 240, 1.0 / 30);
            _last = now;
            foreach (var s in Active.ToArray())
            {
                bool keep;
                try { keep = s.Step(dt); }
                catch { keep = false; s._running = false; }
                if (!keep) Active.Remove(s);
            }
            if (Active.Count == 0) Unhook();
        }
    }
}

/// <summary>
/// 弹簧缓动（给 Storyboard / DoubleAnimation 用，例如对话框升起、Toast 弹出、页面切换）。
/// f(t) = 1 − e^(−ζωt)·(cos ω_d t + ζω/ω_d · sin ω_d t)，ω 按「t = 1 时基本停稳」选取，最后归一到 1。
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public double Damping { get; set; } = 0.6;
    /// <summary>振荡次数（大约），越大回弹越多。</summary>
    public double Oscillations { get; set; } = 1.2;

    public SpringEase() { EasingMode = EasingMode.EaseIn; }
    public SpringEase(double damping, double oscillations = 1.2) : this() { Damping = damping; Oscillations = oscillations; }

    protected override double EaseInCore(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        var z = Math.Clamp(Damping, 0.05, 0.98);
        var wd = 2 * Math.PI * Math.Max(0.3, Oscillations);
        var w = wd / Math.Sqrt(1 - z * z);
        var decay = Math.Exp(-z * w * t);
        var v = 1 - decay * (Math.Cos(wd * t) + z * w / wd * Math.Sin(wd * t));
        // 归一：保证 t = 1 时正好等于 1（残余振幅很小）
        var end = 1 - Math.Exp(-z * w) * (Math.Cos(wd) + z * w / wd * Math.Sin(wd));
        return end == 0 ? v : v / end;
    }

    protected override Freezable CreateInstanceCore() => new SpringEase(Damping, Oscillations);
}
