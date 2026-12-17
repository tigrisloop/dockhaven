using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace Dockhaven.Models;

public sealed class DockApp(string name, string executablePath) : INotifyPropertyChanged
{
    public string Name { get; } = name;
    public string ExecutablePath { get; } = executablePath;
    public event PropertyChangedEventHandler? PropertyChanged;
    private bool _hasNotification;
    private int _notificationCount;
    private bool _isForeground;
    private Dockhaven.Services.IndicatorStyle _indicator;
    private Dockhaven.Services.AudioBadge _audio;
    private int _windowCount;
    private BitmapSource? _icon;
    public string? LaunchArguments { get; init; }

    [JsonIgnore]
    public string? ShortcutPath { get; init; }

    /// <summary>Added by the user from the dock (app, file, folder or web link), kept in settings.</summary>
    [JsonIgnore]
    public bool IsCustomShortcut { get; init; }

    [JsonIgnore]
    public BitmapSource? Icon { get => _icon; set => SetField(ref _icon, value); }

    [JsonIgnore]
    public bool HasNotification
    {
        get => _hasNotification;
        set { if (SetField(ref _hasNotification, value)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNotificationDot))); }
    }

    /// <summary>How many Windows notifications this app has waiting (0 when none or when badges are off).</summary>
    [JsonIgnore]
    public int NotificationCount
    {
        get => _notificationCount;
        set
        {
            if (!SetField(ref _notificationCount, value)) return;
            foreach (var name in new[] { nameof(HasNotificationCount), nameof(ShowNotificationDot), nameof(NotificationCountText), nameof(AccessibleName) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    [JsonIgnore] public bool HasNotificationCount => _notificationCount > 0;

    /// <summary>The old dot is only for a window that flashes and has no counted notification.</summary>
    [JsonIgnore] public bool ShowNotificationDot => _hasNotification && _notificationCount == 0;

    [JsonIgnore] public string NotificationCountText => Dockhaven.Widgets.NotificationList.BadgeText(_notificationCount);

    /// <summary>What a screen reader says for the icon: the name, and the count when there is one.</summary>
    [JsonIgnore]
    public string AccessibleName => (_notificationCount > 0
        ? Name + ", " + Dockhaven.Services.UiText.Format("NotificationsCount", Dockhaven.Widgets.NotificationList.BadgeText(_notificationCount))
        : Name) + (_audio == Dockhaven.Services.AudioBadge.None ? "" : ", " + Dockhaven.Services.DockAudioBadges.Describe(_audio));

    /// <summary>Whether the app plays sound (speaker badge) or is muted. Always None unless the speaker badge setting is on.</summary>
    [JsonIgnore]
    public Dockhaven.Services.AudioBadge Audio
    {
        get => _audio;
        set
        {
            if (!SetField(ref _audio, value)) return;
            foreach (var name in new[] { nameof(ShowSpeaker), nameof(SpeakerGlyph), nameof(AccessibleName) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    [JsonIgnore] public bool ShowSpeaker => _audio != Dockhaven.Services.AudioBadge.None;
    [JsonIgnore] public string SpeakerGlyph => _audio == Dockhaven.Services.AudioBadge.Muted ? "\uE74F" : "\uE767";

    /// <summary>The running mark the user chose (set by the dock); the marks below follow it.</summary>
    [JsonIgnore]
    public Dockhaven.Services.IndicatorStyle Indicator
    {
        get => _indicator;
        set { if (SetField(ref _indicator, value)) RaiseIndicator(); }
    }

    private int Marks => Dockhaven.Services.DockLayoutKit.Marks(_indicator, IsRunning, _windowCount);
    [JsonIgnore] public bool ShowMark1 => Marks >= 1;
    [JsonIgnore] public bool ShowMark2 => Marks >= 2;
    [JsonIgnore] public bool ShowMark3 => Marks >= 3;
    [JsonIgnore] public bool ShowHalo => Marks >= 1 && Dockhaven.Services.DockLayoutKit.HasHalo(_indicator);
    [JsonIgnore] public double MarkWidth => Dockhaven.Services.DockLayoutKit.MarkSize(_indicator).Width;
    [JsonIgnore] public double MarkHeight => Dockhaven.Services.DockLayoutKit.MarkSize(_indicator).Height;
    [JsonIgnore] public double MarkOpacity => _isForeground ? 1.0 : 0.55;

    private void RaiseIndicator()
    {
        foreach (var name in new[] { nameof(ShowMark1), nameof(ShowMark2), nameof(ShowMark3), nameof(ShowHalo), nameof(MarkWidth), nameof(MarkHeight), nameof(MarkOpacity) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>A spacer or separator placed on the dock by the user: not an app, nothing to start.</summary>
    [JsonIgnore] public bool IsSpacer => Dockhaven.Services.DockLayoutKit.IsSpacer(ExecutablePath);
    [JsonIgnore] public bool IsSeparator => Dockhaven.Services.DockLayoutKit.IsSeparator(ExecutablePath);
    [JsonIgnore] public bool IsLayoutItem => IsSpacer || IsSeparator;

    [JsonIgnore]
    public bool IsRunning => WindowCount > 0;

    [JsonIgnore]
    public bool IsForeground { get => _isForeground; set { if (SetField(ref _isForeground, value)) RaiseIndicator(); } }

    [JsonIgnore]
    public int WindowCount
    {
        get => _windowCount;
        set
        {
            if (SetField(ref _windowCount, value))
            { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRunning))); RaiseIndicator(); }
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}
