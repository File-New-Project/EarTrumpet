using EarTrumpet.DataModel.Audio;
using EarTrumpet.DataModel.Storage;
using EarTrumpet.DataModel.WindowsAudio;
using EarTrumpet.UI.Helpers;
using EarTrumpet.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows.Input;
using Windows.Win32.Media.Audio;
using Xunit;

namespace EarTrumpet.Tests;

public class CollapsedFlyoutTests
{
    private const uint Browser = 10;
    private const uint Game = 20;
    private const uint AudioService = 30;

    private readonly FakeManager _manager = new();
    private readonly FakeDevice _gaming;
    private readonly FakeDevice _chat;
    private readonly FakeDevice _headphones;

    public CollapsedFlyoutTests()
    {
        _gaming = _manager.AddDevice("Gaming");
        _chat = _manager.AddDevice("Chat");
        _headphones = _manager.AddDevice("Headphones");
        _manager.Default = _gaming;
        _gaming.AddApp(Game);
    }

    [Fact]
    public void ShowsDeviceThatHasAnAppAssignedToIt()
    {
        _chat.AddApp(Browser);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);

        Assert.Equal(["Chat", "Gaming"], OpenCollapsed(out _));
    }

    [Fact]
    public void ShowsCommunicationsDeviceThatHasApps()
    {
        _chat.AddApp(Browser);
        _manager.CommunicationsDefault = _chat;

        Assert.Equal(["Chat", "Gaming"], OpenCollapsed(out _));
    }

    [Fact]
    public void HidesCommunicationsDeviceThatOnlyHasSystemSounds()
    {
        _chat.AddApp(0);
        _manager.CommunicationsDefault = _chat;

        Assert.Equal(["Gaming"], OpenCollapsed(out _));
    }

    [Fact]
    public void HidesDeviceWhoseAppsAreNotAssignedToIt()
    {
        _headphones.AddApp(AudioService);
        _headphones.AddApp(Browser);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);

        Assert.Equal(["Gaming"], OpenCollapsed(out _));
    }

    [Fact]
    public void HidesDeviceAgainOnceTheAppIsNoLongerAssigned()
    {
        _chat.AddApp(Browser);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);
        Assert.Equal(["Chat", "Gaming"], OpenCollapsed(out var flyout));

        flyout.ChangeState(FlyoutViewState.Open);
        flyout.BeginClose(InputType.Mouse);
        flyout.ChangeState(FlyoutViewState.Hidden);
        _manager.SetDefaultEndPoint(null, Browser);
        flyout.BeginOpen(InputType.Mouse);

        Assert.Equal(["Gaming"], Names(flyout));
    }

    [Fact]
    public void KeepsAssignedDeviceAndDropsOldDefaultWhenDefaultChanges()
    {
        _chat.AddApp(Browser);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);
        OpenCollapsed(out var flyout);

        _manager.Default = _headphones;

        Assert.Equal(["Chat", "Headphones"], Names(flyout));
    }

    [Fact]
    public void ExpandsAndCollapsesWithoutClosing()
    {
        _chat.AddApp(Browser);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);
        OpenCollapsed(out var flyout);
        flyout.ChangeState(FlyoutViewState.Open);

        flyout.ExpandCollapse.Execute(null);
        Assert.Equal(FlyoutViewState.Open, flyout.State);
        Assert.Equal(["Chat", "Gaming", "Headphones"], Names(flyout).Order());
        Assert.Equal("Gaming", Names(flyout).Last());

        flyout.ExpandCollapse.Execute(null);
        Assert.Equal(FlyoutViewState.Open, flyout.State);
        Assert.Equal(["Chat", "Gaming"], Names(flyout));
    }

    [Fact]
    public void CombinedListShowsEachAppOnceOnTheDefaultDevice()
    {
        _chat.AddApp(Browser);
        _chat.AddApp(Game);
        _headphones.AddApp(AudioService);
        _manager.SetDefaultEndPoint(_chat.Id, Browser);

        Assert.Equal(["Gaming"], OpenCollapsed(out var flyout, isCombined: true));
        Assert.Equal(["app10", "app20", "app30"], Rows(flyout).Select(a => a.AppId));

        _headphones.AddApp(40);
        _headphones.Groups.RemoveAt(0);
        Assert.Equal(["app10", "app20", "app40"], Rows(flyout).Select(a => a.AppId));
    }

    [Fact]
    public void CombinedAppChangesEveryDevice()
    {
        _chat.AddApp(Game);
        OpenCollapsed(out var flyout, isCombined: true);
        var row = Assert.Single(Rows(flyout));
        Assert.True(row.IsMuted);

        _chat.Groups[0].IsMuted = false;
        Assert.False(row.IsMuted);

        row.IsMuted = true;
        Assert.All([_gaming, _chat], d => Assert.True(d.Groups[0].IsMuted));
    }

    [Fact]
    public void ExpandingTheCombinedListRestoresTheAppsOfEachDevice()
    {
        _chat.AddApp(Browser);
        OpenCollapsed(out var flyout, isCombined: true);
        flyout.ChangeState(FlyoutViewState.Open);

        flyout.ExpandCollapse.Execute(null);
        Assert.Equal(3, flyout.Devices.Count);
        Assert.All(flyout.Devices, d => Assert.Same(d.Apps, d.FlyoutApps));

        flyout.ExpandCollapse.Execute(null);
        Assert.Equal(["Gaming"], Names(flyout));
        Assert.Equal(["app10", "app20"], Rows(flyout).Select(a => a.AppId));
    }

    [Fact]
    public void CombinedListFollowsTheDefaultDevice()
    {
        _chat.AddApp(Browser);
        OpenCollapsed(out var flyout, isCombined: true);

        _manager.Default = _chat;

        Assert.Equal(["Chat"], Names(flyout));
        Assert.Equal(["app10", "app20"], Rows(flyout).Select(a => a.AppId));
    }

    [Fact]
    public void CombinedListHidesBackgroundProcessesUnlessTurnedOff()
    {
        _chat.AddApp(AudioService, isRegistered: false);
        OpenCollapsed(out var flyout, isCombined: true);
        Assert.Equal(["app20"], Rows(flyout).Select(a => a.AppId));

        OpenCollapsed(out flyout, isCombined: true, hideBackgroundApps: false);
        Assert.Equal(["app20", "app30"], Rows(flyout).Select(a => a.AppId));
    }

    [Fact]
    public void UnregisteredAppStaysListedAfterItsWindowIsHidden()
    {
        _chat.AddApp(Browser, isRegistered: false);
        _chat.AddApp(AudioService, isRegistered: false);
        var settings = NewSettings();
        var windows = new HashSet<string> { "app10" };
        var apps = new CombinedAppCollection(new DeviceCollectionViewModel(_manager, settings), settings, () => windows);

        apps.Start();
        Assert.Equal(["app10", "app20"], apps.Select(a => a.AppId));

        windows.Clear();
        apps.Start();
        Assert.Equal(["app10", "app20"], apps.Select(a => a.AppId));
    }

    private static AppSettings NewSettings()
    {
        var settings = new AppSettings();
        typeof(AppSettings).GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(settings, new MemorySettings());
        return settings;
    }

    private static ObservableCollection<IAppItemViewModel> Rows(FlyoutViewModel flyout) => flyout.Devices.Single().FlyoutApps;

    private string[] OpenCollapsed(out FlyoutViewModel flyout, bool isCombined = false, bool hideBackgroundApps = true)
    {
        var settings = NewSettings();
        settings.UseCombinedAppList = isCombined;
        settings.HideBackgroundApps = hideBackgroundApps;

        var devices = new DeviceCollectionViewModel(_manager, settings);
        devices.TrayPropertyChanged += () => { };
        flyout = new FlyoutViewModel(devices, () => { }, settings);
        _manager.RaiseDefaultChanged();
        flyout.ChangeState(FlyoutViewState.Hidden);
        flyout.BeginOpen(InputType.Mouse);
        return Names(flyout);
    }

    private static string[] Names(FlyoutViewModel flyout) => flyout.Devices.Select(d => d.DisplayName).ToArray();

    private sealed class MemorySettings : ISettingsBag
    {
        private readonly Dictionary<string, object> _values = [];
        public string Namespace => "";
        public event EventHandler<string> SettingChanged;
        public bool HasKey(string key) => _values.ContainsKey(key);
        public T Get<T>(string key, T defaultValue) => _values.TryGetValue(key, out var value) ? (T)value : defaultValue;
        public void Set<T>(string key, T value)
        {
            _values[key] = value;
            SettingChanged?.Invoke(this, key);
        }
    }

    private sealed class FakeManager : IAudioDeviceManager, IAudioDeviceManagerWindowsAudio
    {
        private readonly Dictionary<uint, string> _assigned = [];
        private IAudioDevice _default;

        public event EventHandler<IAudioDevice> DefaultChanged;
        public event EventHandler Loaded { add { } remove { } }
        public IAudioDevice CommunicationsDefault { get; set; }
        public ObservableCollection<IAudioDevice> Devices { get; } = [];
        public string Kind => AudioDeviceKind.Playback.ToString();
        public IAudioDevice Default
        {
            get => _default;
            set
            {
                _default = value;
                RaiseDefaultChanged();
            }
        }

        public FakeDevice AddDevice(string id)
        {
            var device = new FakeDevice(id, this);
            Devices.Add(device);
            return device;
        }

        public void RaiseDefaultChanged() => DefaultChanged?.Invoke(this, _default);
        public void SetDefaultDevice(IAudioDevice device, ERole role) => throw new NotSupportedException();
        public IAudioDevice GetDefaultDevice(ERole role) => role == ERole.eCommunications ? CommunicationsDefault : _default;
        public void SetDefaultEndPoint(string id, uint processId) => _assigned[processId] = id;
        public string GetDefaultEndPoint(uint processId) => _assigned.GetValueOrDefault(processId);
        public void MoveHiddenAppsToDevice(string appId, string deviceId) { }
        public void UnhideSessionsForProcessId(string deviceId, uint processId) { }
        public void UpdatePeakValues() { }
        public void AddFilter(Func<ObservableCollection<IAudioDevice>, ObservableCollection<IAudioDevice>> filter) { }
        public void RefreshAllDevices() { }
    }

    private abstract class FakeStream(string id) : IStreamWithVolumeControl
    {
        public event PropertyChangedEventHandler PropertyChanged { add { } remove { } }
        public string Id { get; } = id;
        public bool IsMuted { get; set; } = true;
        public float Volume { get; set; }
        public float PeakValue1 => 0;
        public float PeakValue2 => 0;
        public float GetVolumeScalar() => Volume;
        public float GetVolumeLogarithmic() => Volume;
        public void SetVolumeScalar(float value) => Volume = value;
        public void SetVolumeLogarithmic(float value) => Volume = value;
    }

    private sealed class FakeDevice(string id, IAudioDeviceManager parent) : FakeStream(id), IAudioDevice
    {
        public string DisplayName => Id;
        public string IconPath => null;
        public IAudioDeviceManager Parent { get; } = parent;
        public ObservableCollection<IAudioDeviceSession> Groups { get; } = [];
        public void AddFilter(Func<ObservableCollection<IAudioDeviceSession>, ObservableCollection<IAudioDeviceSession>> filter) { }
        public void AddApp(uint processId, bool isRegistered = true) => Groups.Add(new FakeSession(this, processId, isRegistered));
    }

    private sealed class FakeSession(IAudioDevice parent, uint processId, bool isRegistered) : FakeStream($"{parent.Id}|{processId}"), IAudioDeviceSession
    {
        public IEnumerable<IAudioDeviceSessionChannel> Channels => [];
        public IAudioDevice Parent { get; } = parent;
        public string DisplayName => Id;
        public string ExeName => AppId;
        public string IconPath => null;
        public bool IsDesktopApp => true;
        public bool IsRegisteredApp { get; } = isRegistered;
        public bool IsSystemSoundsSession => ProcessId == 0;
        public uint ProcessId { get; } = processId;
        public string AppId => $"app{ProcessId}";
        public string PackageInstallPath => null;
        public SessionState State => SessionState.Active;
        public ObservableCollection<IAudioDeviceSession> Children => null;
    }
}
