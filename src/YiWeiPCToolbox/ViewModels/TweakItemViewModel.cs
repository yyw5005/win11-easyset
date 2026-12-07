using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.ViewModels;

/// <summary>设置卡片的视图模型：读取状态、响应开关 / 下拉框、还原默认、执行附加按钮。</summary>
public sealed partial class TweakItemViewModel : ObservableObject
{
    private bool _suppress;

    public TweakItemViewModel(Tweak tweak)
    {
        Tweak = tweak;
        Options = tweak.Options;
    }

    public Tweak Tweak { get; }
    public string Id => Tweak.Id;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public string Glyph => Tweak.Glyph;
    public RiskLevel Risk => Tweak.Risk;
    public IReadOnlyList<TweakOption> Options { get; }
    public IReadOnlyList<TweakAction> Actions => Tweak.Actions;
    public bool IsToggle => Tweak.IsToggle;
    public bool IsChoice => !Tweak.IsActionOnly && !Tweak.IsToggle;
    public bool HasActions => Tweak.Actions.Count > 0;
    public bool IsSupported => Tweak.IsSupported;
    public string? UnsupportedText => Tweak.IsSupported ? null : Tweak.MinBuildNote;
    public bool CanRestore => Tweak.DefaultKey != null;

    public string? EffectText => Tweak.Effect switch
    {
        ApplyEffect.RestartExplorer => "重启资源管理器生效",
        ApplyEffect.SignOut => "注销后生效",
        ApplyEffect.Reboot => Tweak.Risk == RiskLevel.NeedRestart ? null : "重启后生效",
        _ => null,
    };

    [ObservableProperty] private string? _state;
    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _statusText;
    [ObservableProperty] private bool _isHighlighted;

    public bool IsModified => !IsLoading && Tweak.DefaultKey != null && State != Tweak.DefaultKey;
    public bool IsUnknown => !IsLoading && !Tweak.IsActionOnly && State == null;
    /// <summary>v1.11.0：写入曾被系统拒绝（UCPD / 组策略），卡片标注而不是每次报错。</summary>
    public bool IsLocked => LockedSettings.IsLocked("tweak:" + Tweak.Id);
    public string StateText => IsLocked && State != Tweak.RecommendedKey ? "系统已锁定" : IsUnknown ? "当前为自定义值" : IsModified ? "已修改" : "";

    partial void OnStateChanged(string? value)
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(IsUnknown));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(ShowRestore));
    }

    public bool CanEdit => Tweak.IsSupported && !IsBusy && !IsLoading;
    public bool ShowProgress => IsBusy || IsLoading;
    public bool ShowRestore => CanRestore && IsModified;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(ShowProgress));
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(ShowProgress));
        OnPropertyChanged(nameof(ShowRestore));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(IsUnknown));
        OnPropertyChanged(nameof(StateText));
    }

    /// <summary>开关绑定。</summary>
    public bool IsOn
    {
        get => State == "on";
        set
        {
            if (_suppress || IsLoading || value == (State == "on")) return;
            _ = RequestAsync(value ? "on" : "off");
        }
    }

    /// <summary>下拉框绑定。</summary>
    public TweakOption? SelectedOption
    {
        get => Tweak.Option(State);
        set
        {
            if (_suppress || IsLoading || value == null || value.Key == State) return;
            _ = RequestAsync(value.Key);
        }
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var (state, status) = await Task.Run(() =>
            {
                string? s = null, st = null;
                try { s = Tweak.IsActionOnly ? null : Tweak.ReadState(); } catch (Exception e) { Logger.Warn($"读取 {Tweak.Id} 失败：{e.Message}"); }
                try { st = Tweak.StatusProvider?.Invoke(); } catch { }
                return (s, st);
            });
            _suppress = true;
            State = state;
            StatusText = status;
        }
        finally
        {
            _suppress = false;
            IsLoading = false;
            OnPropertyChanged(nameof(IsLocked));
            OnPropertyChanged(nameof(StateText));
        }
    }

    private async Task RequestAsync(string key)
    {
        if (IsBusy) { RefreshBindings(); return; }
        IsBusy = true;
        try
        {
            var applied = await Shell.ApplyTweakAsync(Tweak, key);
            if (!applied) RefreshBindings();
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>用户取消或失败时，把开关 / 下拉框弹回真实状态。</summary>
    private void RefreshBindings()
    {
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(IsOn));
            OnPropertyChanged(nameof(SelectedOption));
        });
    }

    [RelayCommand]
    private async Task RestoreDefaultAsync()
    {
        if (Tweak.DefaultKey == null || State == Tweak.DefaultKey) return;
        await RequestAsync(Tweak.DefaultKey);
    }

    [RelayCommand]
    private async Task RunActionAsync(TweakAction? action)
    {
        if (action == null || IsBusy) return;
        IsBusy = true;
        try
        {
            var msg = await action.Run();
            if (!string.IsNullOrEmpty(msg)) Shell.Toast.Success(Title, msg);
        }
        catch (Exception e)
        {
            Shell.ShowError(Title, e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Flash()
    {
        IsHighlighted = true;
        _ = Task.Delay(2400).ContinueWith(_ => Application.Current.Dispatcher.BeginInvoke(() => IsHighlighted = false));
    }
}
