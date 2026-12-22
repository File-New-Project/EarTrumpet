using EarTrumpet.DataModel.Audio;
using EarTrumpet.Interop.MMDeviceAPI;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using Windows.Win32;
using Windows.Win32.Media.Audio;

namespace EarTrumpet.DataModel.WindowsAudio.Internal;

internal class AudioDeviceSessionCollection : IAudioSessionNotification
{
    public ObservableCollection<IAudioDeviceSession> Sessions => _sessions;

    private readonly Dispatcher _dispatcher;
    private readonly ObservableCollection<IAudioDeviceSession> _sessions = [];
    private readonly List<IAudioDeviceSession> _movedSessions = [];
    private IAudioSessionManager2 _sessionManager;
    private WeakReference<IAudioDevice> _parent;
    private DispatcherTimer _retryTimer;
    private int _retriesLeft = 5;

    public AudioDeviceSessionCollection(IAudioDevice parent, IMMDevice device, Dispatcher foregroundDispatcher)
    {
        _parent = new WeakReference<IAudioDevice>(parent);
        _dispatcher = foregroundDispatcher;

        if (!TryInitialize(device))
        {
            ScheduleRetry(device);
        }
    }

    private bool TryInitialize(IMMDevice device)
    {
        try
        {
            var sessionManager = device.Activate<IAudioSessionManager2>();
            sessionManager.RegisterSessionNotification(this);
            _sessionManager = sessionManager;

            var enumerator = sessionManager.GetSessionEnumerator();
            enumerator.GetCount(out var count);

            for (var i = 0; i < count; i++)
            {
                enumerator.GetSession(i, out var session);
                CreateAndAddSession(session);
            }
            return true;
        }
        catch (Exception ex)
        {
            device.GetId(out var deviceId);
            Trace.WriteLine($"AudioDeviceSessionCollection Create dev={deviceId} {ex}");
            // Registered but could not enumerate: new sessions still arrive via notifications, do not register twice.
            return _sessionManager != null;
        }
    }

    // When EarTrumpet starts with Windows the audio service may not be ready yet; without a retry this device would
    // stay empty until the app is restarted.
    private void ScheduleRetry(IMMDevice device)
    {
        _dispatcher.BeginInvoke((Action)(() =>
        {
            _retryTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(2) };
            _retryTimer.Tick += (_, __) =>
            {
                if (TryInitialize(device) || --_retriesLeft <= 0)
                {
                    _retryTimer.Stop();
                }
            };
            _retryTimer.Start();
        }));
    }

    ~AudioDeviceSessionCollection()
    {
        // An exception escaping a finalizer terminates the process, and the device may already be invalidated or
        // activation may have failed (_sessionManager null).
        try
        {
            foreach (var session in _sessions)
            {
                session.PropertyChanged -= Session_PropertyChanged;
            }

            foreach (var session in _movedSessions)
            {
                session.PropertyChanged -= MovedSession_PropertyChanged;
            }

            _sessionManager?.UnregisterSessionNotification(this);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"AudioDeviceSessionCollection dtor Failed: {ex}");
        }
    }

    public void Close()
    {
        try
        {
            _sessionManager?.UnregisterSessionNotification(this);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"AudioDeviceSessionCollection Close Failed: {ex}");
        }
    }

    private void CreateAndAddSession(IAudioSessionControl session)
    {
        try
        {
            if (!_parent.TryGetTarget(out var parent))
            {
                throw new Exception("Device session parent is invalid but device is still notifying.");
            }

            var newSession = new AudioDeviceSession(parent, session, _dispatcher);
            _dispatcher.BeginInvoke((Action)(() =>
            {
                if (newSession.State == SessionState.Moved)
                {
                    _movedSessions.Add(newSession);
                    newSession.PropertyChanged += MovedSession_PropertyChanged;
                }
                else if (newSession.State != SessionState.Expired)
                {
                    AddSession(newSession);
                }
            }));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"AudioDeviceSessionCollection CreateAndAddSession {ex}");
        }
    }

    void IAudioSessionNotification.OnSessionCreated(IAudioSessionControl NewSession)
    {
        Trace.WriteLine($"AudioDeviceSessionCollection OnSessionCreated");
        CreateAndAddSession(NewSession);
    }

    private void AddSession(IAudioDeviceSession session)
    {
        Trace.WriteLine($"AudioDeviceSessionCollection AddSession {session.ExeName} {session.Id}");

        session.PropertyChanged += Session_PropertyChanged;

        if (_parent.TryGetTarget(out var parent))
        {
            foreach (AudioDeviceSessionGroup appGroup in _sessions)
            {
                if (appGroup.AppId == session.AppId)
                {
                    foreach (AudioDeviceSessionGroup appSessionGroup in appGroup.Sessions)
                    {
                        if (appSessionGroup.GroupingParam == ((IAudioDeviceSessionInternal)session).GroupingParam)
                        {
                            // If there is a session in the same process, inherit safely.
                            // (Avoids a minesweeper ad playing at max volume when app should be muted)
                            session.IsMuted = session.IsMuted || appSessionGroup.IsMuted;
                            appSessionGroup.AddSession(session);
                            return;
                        }
                    }

                    session.IsMuted = session.IsMuted || appGroup.IsMuted;
                    appGroup.AddSession(new AudioDeviceSessionGroup(parent, session));
                    return;
                }
            }

            _sessions.Add(new AudioDeviceSessionGroup(parent, new AudioDeviceSessionGroup(parent, session)));
        }
    }

    internal void UnHideSessionsForProcessId(uint processId)
    {
        foreach (var session in _movedSessions.ToArray())  // Use snapshot since enumeration will be modified.
        {
            if (session.ProcessId == processId)
            {
                _movedSessions.Remove(session);
                session.PropertyChanged -= MovedSession_PropertyChanged;

                ((IAudioDeviceSessionInternal)session).UnHide();

                AddSession(session);
            }
        }
    }

    public void MoveHiddenAppsToDevice(string appId, string id)
    {
        foreach (var session in _movedSessions)
        {
            if (session.AppId == appId)
            {
                ((IAudioDeviceSessionInternal)session).MoveToDevice(id, false);
            }
        }
    }

    private void RemoveSession(IAudioDeviceSession session)
    {
        Trace.WriteLine($"AudioDeviceSessionCollection RemoveSession {session.ExeName} {session.Id}");

        session.PropertyChanged -= Session_PropertyChanged;

        foreach (AudioDeviceSessionGroup appGroup in _sessions)
        {
            foreach (AudioDeviceSessionGroup appSessionGroup in appGroup.Sessions)
            {
                if (appSessionGroup.Sessions.Contains(session))
                {
                    appSessionGroup.RemoveSession(session);

                    // Delete the now-empty app session group.
                    if (!appSessionGroup.Sessions.Any())
                    {
                        appGroup.RemoveSession(appSessionGroup);
                        break;
                    }
                }
            }

            // Delete the now-empty app.
            if (!appGroup.Sessions.Any())
            {
                _sessions.Remove(appGroup);
                break;
            }
        }
    }

    private void Session_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var session = (IAudioDeviceSession)sender;

        if (e.PropertyName == nameof(session.State))
        {
            if (session.State == SessionState.Expired)
            {
                RemoveSession(session);
            }
            else if (session.State == SessionState.Moved)
            {
                RemoveSession(session);
                _movedSessions.Add(session);
                session.PropertyChanged += MovedSession_PropertyChanged;
            }
        }
    }

    private void MovedSession_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var session = (IAudioDeviceSession)sender;

        if (e.PropertyName == nameof(session.State) && session.State == SessionState.Active)
        {
            _movedSessions.Remove(session);
            session.PropertyChanged -= MovedSession_PropertyChanged;

            AddSession(session);
        }
        else if (e.PropertyName == nameof(session.State) && session.State == SessionState.Expired)
        {
            _movedSessions.Remove(session);
            session.PropertyChanged -= MovedSession_PropertyChanged;
        }
    }
}
