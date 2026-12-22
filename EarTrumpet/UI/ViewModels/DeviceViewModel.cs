using EarTrumpet.DataModel.Audio;
using EarTrumpet.DataModel.WindowsAudio;
using EarTrumpet.Extensions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Windows.Win32.Media.Audio;

namespace EarTrumpet.UI.ViewModels;

public class DeviceViewModel : AudioSessionViewModel, IDeviceViewModel
{
    public class DisplayNameComparer : IComparer<DeviceViewModel>
    {
        public int Compare(DeviceViewModel one, DeviceViewModel two)
        {
            return string.Compare(one.DisplayName, two.DisplayName, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    public static readonly DisplayNameComparer CompareByDisplayName = new();

    public enum DeviceIconKind
    {
        Mute,
        Bar0,
        Bar1,
        Bar2,
        Bar3,
        Microphone,
    }

    public string DisplayName => _device.DisplayName;
    public string AccessibleName => IsMuted ? Properties.Resources.AppOrDeviceMutedFormatAccessibleText.Replace("{Name}", DisplayName) :
        Properties.Resources.AppOrDeviceFormatAccessibleText.Replace("{Name}", DisplayName).Replace("{Volume}", Volume.ToString(CultureInfo.CurrentCulture));
    public string DeviceDescription => ((IAudioDeviceWindowsAudio)_device).DeviceDescription;
    public string EnumeratorName => ((IAudioDeviceWindowsAudio)_device).EnumeratorName;
    public string InterfaceName => ((IAudioDeviceWindowsAudio)_device).InterfaceName;
    public ObservableCollection<IAppItemViewModel> Apps { get; }

    public ObservableCollection<IAppItemViewModel> FlyoutApps
    {
        get => _flyoutApps;
        set
        {
            if (_flyoutApps != value)
            {
                _flyoutApps = value;
                RaisePropertyChanged(nameof(FlyoutApps));
            }
        }
    }

    public bool IsDisplayNameVisible
    {
        get => _isDisplayNameVisible;
        set
        {
            if (_isDisplayNameVisible != value)
            {
                _isDisplayNameVisible = value;
                RaisePropertyChanged(nameof(IsDisplayNameVisible));
            }
        }
    }

    public DeviceIconKind IconKind
    {
        get => _iconKind;
        set
        {
            if (_iconKind != value)
            {
                _iconKind = value;
                RaisePropertyChanged(nameof(IconKind));
            }
        }
    }

    protected readonly IAudioDevice _device;
    protected readonly IAudioDeviceManager _deviceManager;
    protected readonly WeakReference<DeviceCollectionViewModel> _parent;
    private bool _isDisplayNameVisible;
    private ObservableCollection<IAppItemViewModel> _flyoutApps;
    private DeviceIconKind _iconKind;

    public DeviceViewModel(DeviceCollectionViewModel parent, IAudioDeviceManager deviceManager, IAudioDevice device) : base(device)
    {
        _deviceManager = deviceManager;
        _device = device;
        _parent = new WeakReference<DeviceCollectionViewModel>(parent);
        Apps = [];
        FlyoutApps = Apps;

        _device.PropertyChanged += OnPropertyChanged;
        _device.Groups.CollectionChanged += OnCollectionChanged;

        foreach (var session in _device.Groups)
        {
            Apps.AddSorted(new AppItemViewModel(this, session), AppItemViewModel.CompareByExeName);
        }

        UpdateMasterVolumeIcon();
    }

    ~DeviceViewModel()
    {
        _device.PropertyChanged -= OnPropertyChanged;
        _device.Groups.CollectionChanged -= OnCollectionChanged;
    }

    private void OnPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(_device.IsMuted) ||
            e.PropertyName == nameof(_device.Volume))
        {
            UpdateMasterVolumeIcon();
            RaisePropertyChanged(nameof(AccessibleName));
        }
        else if (e.PropertyName == nameof(_device.DisplayName))
        {
            RaisePropertyChanged(nameof(DisplayName));
            RaisePropertyChanged(nameof(AccessibleName));
        }
    }

    public override void UpdatePeakValueForeground()
    {
        base.UpdatePeakValueForeground();

        foreach (var app in Apps)
        {
            app.UpdatePeakValueForeground();
        }
    }

    private void UpdateMasterVolumeIcon()
    {
        if (_device.Parent.Kind == AudioDeviceKind.Recording.ToString())
        {
            IconKind = DeviceIconKind.Microphone;
        }
        else
        {
            var isOnWindows11 = Environment.OSVersion.IsAtLeast(OSVersions.Windows11);
            if (_device.IsMuted)
            {
                IconKind = DeviceIconKind.Mute;
            }
            else if (App.Settings.UseLogarithmicVolume)
            {
                if (isOnWindows11)
                {
                    IconKind = _device.Volume switch
                    {
                        >= - 6.1f => DeviceIconKind.Bar3,
                        >= -16.5f => DeviceIconKind.Bar2,
                        >  -96.0f => DeviceIconKind.Bar1,
                        _         => DeviceIconKind.Bar0,
                    };
                }
                else
                {
                    IconKind = _device.Volume switch
                    {
                        >= - 6.4f => DeviceIconKind.Bar3,
                        >= -17.0f => DeviceIconKind.Bar2,
                        >  -96.0f => DeviceIconKind.Bar1,
                        _         => DeviceIconKind.Bar0,
                    };
                }
            }
            else if (isOnWindows11 && _device.Volume > 0.66f)
            {
                IconKind = DeviceIconKind.Bar3;
            }
            else if (!isOnWindows11 && _device.Volume >= 0.66f)
            {
                IconKind = DeviceIconKind.Bar3;
            }
            else if (isOnWindows11 && _device.Volume > 0.33f)
            {
                IconKind = DeviceIconKind.Bar2;
            }
            else if (!isOnWindows11 && _device.Volume >= 0.33f)
            {
                IconKind = DeviceIconKind.Bar2;
            }
            else if (_device.Volume > 0.00f)
            {
                IconKind = DeviceIconKind.Bar1;
            }
            else
            {
                IconKind = DeviceIconKind.Bar0;
            }
        }
    }

    private void OnCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
                Debug.Assert(e.NewItems.Count == 1);
                AddSession((IAudioDeviceSession)e.NewItems[0]);
                break;

            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
                Debug.Assert(e.OldItems.Count == 1);
                var existing = Apps.FirstOrDefault(x => x.Id == ((IAudioDeviceSession)e.OldItems[0]).Id);
                if (existing != null)
                {
                    Apps.Remove(existing);
                }
                break;

            default:
                throw new NotImplementedException();
        }
    }

    private void AddSession(IAudioDeviceSession session)
    {
        var newSession = new AppItemViewModel(this, session);

        foreach (var app in Apps)
        {
            if (app.DoesGroupWith(newSession))
            {
                // Remove the fake app entry after copying any changes the user did.
                newSession.Volume = app.Volume;
                newSession.IsMuted = app.IsMuted;
                Apps.Remove(app);
                break;
            }
        }

        Apps.AddSorted(newSession, AppItemViewModel.CompareByExeName);
    }

    public void AppMovingToThisDevice(TemporaryAppItemViewModel app)
    {
        app.Expired += OnAppExpired;

        foreach (var childApp in app.ChildApps)
        {
            ((IAudioDeviceManagerWindowsAudio)_deviceManager).UnhideSessionsForProcessId(_device.Id, childApp.ProcessId);
        }

        var hasExistingAppGroup = false;
        foreach (var a in Apps)
        {
            if (a.DoesGroupWith(app))
            {
                hasExistingAppGroup = true;
                break;
            }
        }

        if (!hasExistingAppGroup)
        {
            Apps.AddSorted(app, AppItemViewModel.CompareByExeName);
        }
    }

    private void OnAppExpired(object sender, EventArgs e)
    {
        var app = (TemporaryAppItemViewModel)sender;
        if (Apps.Contains(app))
        {
            app.Expired -= OnAppExpired;
            Apps.Remove(app);
        }
    }

    internal void AppLeavingFromThisDevice(IAppItemViewModel app)
    {
        if (app is TemporaryAppItemViewModel)
        {
            Apps.Remove(app);
        }
    }

    internal bool ShouldShowWhenCollapsed()
    {
        if (_deviceManager is not IAudioDeviceManagerWindowsAudio manager)
        {
            return false;
        }

        try
        {
            var isCommunicationsDefault = manager.GetDefaultDevice(ERole.eCommunications)?.Id == Id;
            return Apps.Any(app => app.IsMovable && (isCommunicationsDefault || app.PersistedOutputDevice == Id));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"DeviceViewModel ShouldShowWhenCollapsed Failed: {ex}");
            return false;
        }
    }

    public void MakeDefaultDevice() => _deviceManager.Default = _device;
    public void IncrementVolume(float delta) => Volume += delta;
    public override string ToString() => AccessibleName;
}
