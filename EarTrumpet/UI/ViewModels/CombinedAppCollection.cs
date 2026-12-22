using EarTrumpet.Extensions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;

namespace EarTrumpet.UI.ViewModels;

internal class CombinedAppCollection : ObservableCollection<IAppItemViewModel>
{
    private readonly DeviceCollectionViewModel _mainViewModel;
    private readonly AppSettings _settings;
    private readonly Func<ISet<string>> _getProcessNamesWithWindow;
    private readonly HashSet<string> _appIdsSeenWithWindow = [];
    private DeviceViewModel[] _devices = [];
    private bool _isStarted;

    public CombinedAppCollection(DeviceCollectionViewModel mainViewModel, AppSettings settings, Func<ISet<string>> getProcessNamesWithWindow)
    {
        _mainViewModel = mainViewModel;
        _settings = settings;
        _getProcessNamesWithWindow = getProcessNamesWithWindow;
    }

    public void Start()
    {
        if (!_isStarted)
        {
            _isStarted = true;
            _mainViewModel.AllDevices.CollectionChanged += OnSourceChanged;
        }
        Refresh();
    }

    public void Stop()
    {
        if (_isStarted)
        {
            _isStarted = false;
            _mainViewModel.AllDevices.CollectionChanged -= OnSourceChanged;
            Refresh();
        }
    }

    private void OnSourceChanged(object sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        foreach (var device in _devices)
        {
            device.Apps.CollectionChanged -= OnSourceChanged;
        }

        _devices = _isStarted ? [.. _mainViewModel.AllDevices.OrderByDescending(d => d == _mainViewModel.Default)] : [];
        foreach (var device in _devices)
        {
            device.Apps.CollectionChanged += OnSourceChanged;
        }

        var groups = _devices.SelectMany(d => d.Apps).GroupBy(app => app.AppId).ToArray();
        if (_settings.HideBackgroundApps)
        {
            groups = WithoutBackgroundApps(groups);
        }

        foreach (var row in this.Cast<CombinedAppItemViewModel>().ToArray())
        {
            if (!groups.Any(g => g.Key == row.AppId))
            {
                Remove(row);
                row.Release();
            }
        }

        foreach (var group in groups)
        {
            var row = this.Cast<CombinedAppItemViewModel>().FirstOrDefault(r => r.AppId == group.Key);
            if (row != null)
            {
                row.SetApps(group);
            }
            else
            {
                this.AddSorted(new CombinedAppItemViewModel(group), AppItemViewModel.CompareByExeName);
            }
        }
    }

    private IGrouping<string, IAppItemViewModel>[] WithoutBackgroundApps(IGrouping<string, IAppItemViewModel>[] groups)
    {
        bool IsKnownApp(IGrouping<string, IAppItemViewModel> group) =>
            _appIdsSeenWithWindow.Contains(group.Key) || group.Any(app => app.IsRegisteredApp);

        var unknown = groups.Where(group => !IsKnownApp(group)).ToArray();
        if (unknown.Length > 0)
        {
            var names = _getProcessNamesWithWindow();
            _appIdsSeenWithWindow.UnionWith(unknown.Where(group => names.Contains(group.First().ExeName)).Select(group => group.Key));
        }
        return groups.Where(IsKnownApp).ToArray();
    }
}
