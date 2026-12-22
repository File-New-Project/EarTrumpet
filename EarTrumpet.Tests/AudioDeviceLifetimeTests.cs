using EarTrumpet.DataModel.Audio;
using EarTrumpet.DataModel.Storage;
using EarTrumpet.DataModel.WindowsAudio;
using EarTrumpet.DataModel.WindowsAudio.Internal;
using EarTrumpet.Extensions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Xunit;

namespace EarTrumpet.Tests;

public class AudioDeviceLifetimeTests
{
    [Fact]
    public void RemovingDeviceClosesIt()
    {
        var device = new FakeDevice();
        var manager = Uninitialized<AudioDeviceManager>();
        SetField(manager, "_deviceMap", new ConcurrentDictionary<string, IAudioDevice> { [device.Id] = device });
        SetField(manager, "_devices", new ObservableCollection<IAudioDevice> { device });

        Invoke(manager, "Remove", device);

        Assert.True(device.Closed.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void MovedSessionIsReleasedWhenItExpires()
    {
        var session = new FakeSession();
        var moved = new List<IAudioDeviceSession> { session };
        var sessions = Uninitialized<AudioDeviceSessionCollection>();
        SetField(sessions, "_movedSessions", moved);
        session.PropertyChanged += (PropertyChangedEventHandler)Method(sessions, "MovedSession_PropertyChanged")
            .CreateDelegate(typeof(PropertyChangedEventHandler), sessions);

        session.ChangeState(SessionState.Inactive);
        Assert.Single(moved);

        session.ChangeState(SessionState.Expired);
        Assert.Empty(moved);
        Assert.False(session.HasListeners);
    }

    [Fact]
    public void LogarithmicVolumeReadsBackAsSet()
    {
        var settings = new AppSettings();
        SetField(settings, "_settings", new DefaultSettings());
        typeof(App).GetProperty(nameof(App.Settings)).SetValue(null, settings);
        var session = Uninitialized<AudioDeviceSession>();
        SetField(session, "_simpleVolume", new FakeSimpleVolume());

        session.SetVolumeLogarithmic(-20);

        Assert.Equal(-20f, session.GetVolumeLogarithmic(), 3);
        Assert.Equal((-20f).LogToLinear(), session.GetVolumeScalar(), 3);
    }

    [Fact]
    public void RefreshUnregistersThePreviousNotifications()
    {
        var enumerator = DispatchProxy.Create<IMMDeviceEnumerator, RecordingProxy>();
        var manager = Uninitialized<AudioDeviceManager>();
        SetField(manager, "_enumerator", enumerator);
        SetField(manager, "<Devices>k__BackingField", new ObservableCollection<IAudioDevice>());

        Record.Exception(manager.RefreshAllDevices);

        Assert.True(((RecordingProxy)(object)enumerator).Unregistered.Wait(TimeSpan.FromSeconds(5)));
    }

    private static T Uninitialized<T>()
    {
        var instance = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(instance);
        return instance;
    }

    private static MethodInfo Method(object target, string name)
        => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);

    private static void Invoke(object target, string name, params object[] args) => Method(target, name).Invoke(target, args);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

    public class RecordingProxy : DispatchProxy
    {
        public ManualResetEventSlim Unregistered { get; } = new();

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "UnregisterEndpointNotificationCallback")
            {
                Unregistered.Set();
            }
            return method.ReturnType == typeof(void) ? null : RuntimeHelpers.GetUninitializedObject(method.ReturnType);
        }
    }

    private sealed unsafe class FakeSimpleVolume : ISimpleAudioVolume
    {
        public void SetMasterVolume(float fLevel, Guid* EventContext) { }
        public void GetMasterVolume(out float pfLevel) => pfLevel = 0;
        public void SetMute(BOOL bMute, Guid* EventContext) { }
        public void GetMute(BOOL* pbMute) { }
    }

    private sealed class DefaultSettings : ISettingsBag
    {
        public string Namespace => "";
        public event EventHandler<string> SettingChanged { add { } remove { } }
        public bool HasKey(string key) => false;
        public T Get<T>(string key, T defaultValue) => defaultValue;
        public void Set<T>(string key, T value) { }
    }

    private abstract class FakeStream : IStreamWithVolumeControl
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public bool HasListeners => PropertyChanged != null;
        public string Id => "fake";
        public bool IsMuted { get; set; }
        public float Volume { get; set; }
        public float PeakValue1 => 0;
        public float PeakValue2 => 0;
        public float GetVolumeScalar() => Volume;
        public float GetVolumeLogarithmic() => Volume;
        public void SetVolumeScalar(float value) => Volume = value;
        public void SetVolumeLogarithmic(float value) => Volume = value;
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class FakeDevice : FakeStream, IAudioDevice, IAudioDeviceInternal
    {
        public ManualResetEventSlim Closed { get; } = new();
        public string DisplayName => Id;
        public string IconPath => null;
        public IAudioDeviceManager Parent => null;
        public ObservableCollection<IAudioDeviceSession> Groups { get; } = [];
        public void AddFilter(Func<ObservableCollection<IAudioDeviceSession>, ObservableCollection<IAudioDeviceSession>> filter) { }
        public void UpdatePeakValue() { }
        public void MoveHiddenAppsToDevice(string appId, string id) { }
        public void UnhideSessionsForProcessId(uint processId) { }
        public void Close() => Closed.Set();
    }

    private sealed class FakeSession : FakeStream, IAudioDeviceSession
    {
        public IEnumerable<IAudioDeviceSessionChannel> Channels => [];
        public IAudioDevice Parent => null;
        public string DisplayName => Id;
        public string ExeName => Id;
        public string IconPath => null;
        public bool IsDesktopApp => true;
        public bool IsRegisteredApp => true;
        public bool IsSystemSoundsSession => false;
        public uint ProcessId => 1;
        public string AppId => Id;
        public string PackageInstallPath => null;
        public SessionState State { get; private set; } = SessionState.Moved;
        public ObservableCollection<IAudioDeviceSession> Children => null;

        public void ChangeState(SessionState state)
        {
            State = state;
            Raise(nameof(State));
        }
    }
}
