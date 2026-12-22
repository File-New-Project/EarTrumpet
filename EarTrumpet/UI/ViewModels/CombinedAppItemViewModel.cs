using EarTrumpet.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media;

namespace EarTrumpet.UI.ViewModels;

public class CombinedAppItemViewModel : BindableBase, IAppItemViewModel
{
    private IAppItemViewModel[] _apps = [];

    internal IAppItemViewModel Primary => _apps[0];

    public string Id => Primary.Id;
    public string AppId { get; }
    public string ExeName { get; }
    public Color Background => Primary.Background;
    public string DisplayName => Primary.DisplayName;
    public string PackageInstallPath => Primary.PackageInstallPath;
    public char IconText => Primary.IconText;
    public string IconPath => Primary.IconPath;
    public bool IsDesktopApp => Primary.IsDesktopApp;
    public bool IsRegisteredApp => _apps.Any(app => app.IsRegisteredApp);
    public bool IsExpanded => false;
    public bool IsMovable => Primary.IsMovable;
    public string PersistedOutputDevice => Primary.PersistedOutputDevice;
    public uint ProcessId => Primary.ProcessId;
    public IDeviceViewModel Parent => Primary.Parent;
    public float PeakValue1 => _apps.Max(app => app.PeakValue1);
    public float PeakValue2 => _apps.Max(app => app.PeakValue2);
    public ICommand ToggleMute { get; }

    public ObservableCollection<IAppItemViewModel> ChildApps => _apps.Length == 1 ?
        Primary.ChildApps :
        new ObservableCollection<IAppItemViewModel>(_apps.SelectMany(app => app.ChildApps ?? []));

    public bool IsMuted
    {
        get => _apps.All(app => app.IsMuted);
        set
        {
            foreach (var app in _apps)
            {
                app.IsMuted = value;
            }
        }
    }

    public float Volume
    {
        get => Primary.Volume;
        set
        {
            foreach (var app in _apps)
            {
                app.Volume = value;
            }
        }
    }

    internal CombinedAppItemViewModel(IEnumerable<IAppItemViewModel> apps)
    {
        ToggleMute = new RelayCommand(() => IsMuted = !IsMuted);
        SetApps(apps);
        AppId = Primary.AppId;
        ExeName = Primary.ExeName;
    }

    internal void SetApps(IEnumerable<IAppItemViewModel> apps)
    {
        var newApps = apps.ToArray();
        if (_apps.SequenceEqual(newApps))
        {
            return;
        }

        Release();
        _apps = newApps;
        foreach (var app in _apps)
        {
            app.PropertyChanged += App_PropertyChanged;
        }
        RaisePropertyChanged(string.Empty);
    }

    internal void Release()
    {
        foreach (var app in _apps)
        {
            app.PropertyChanged -= App_PropertyChanged;
        }
    }

    private void App_PropertyChanged(object sender, PropertyChangedEventArgs e) => RaisePropertyChanged(e.PropertyName);

    public bool DoesGroupWith(IAppItemViewModel app) => AppId == app.AppId;

    public void MoveToDevice(string id, bool hide)
    {
        foreach (var app in _apps)
        {
            app.MoveToDevice(id, hide);
        }
    }

    public void UpdatePeakValueForeground()
    {
        foreach (var app in _apps)
        {
            app.UpdatePeakValueForeground();
        }
    }

    public void UpdatePeakValueBackground()
    {
        foreach (var app in _apps)
        {
            app.UpdatePeakValueBackground();
        }
    }

    public override string ToString() => Primary.ToString();
}
