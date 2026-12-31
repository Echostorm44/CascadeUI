using Cascade.UI.Backend.Etch;
using System.Diagnostics;

namespace Cascade.UI;

/// <summary>
/// The central static API for application lifecycle, window management,
/// tray icon, global hotkeys, and platform services. All members are
/// thread-safe unless documented otherwise.
/// </summary>
public static class App
{
    // ── Internal State ────────────────────────────────────────────────

    internal static Win32Window? nativeWindow;
    internal static CocoaWindow? nativeCocoaWindow;
    internal static X11Window? nativeLinuxWindow;
    internal static WaylandWindow? nativeLinuxWaylandWindow;
    internal static FrameOrchestrator? activeOrchestrator;
    internal static EtchBackendProvider? activeBackendProvider;

    private static readonly List<Func<Task>> shutdownHandlers = [];
    private static readonly List<Action> sessionEndingHandlers = [];
    private static Action<string[]>? secondInstanceHandler;
    private static Action<Uri>? deepLinkHandler;
    private static Action<string[]>? filesDroppedHandler;
    private static SingleInstanceGuard? singleInstanceGuard;

    // ── Window Management ────────────────────────────────────────────

    /// <summary>
    /// The primary application window. Provides methods for minimize,
    /// maximize, close, positioning, and window state properties.
    /// </summary>
    public static AppWindow Window { get; } = new();

    // ── Tray ─────────────────────────────────────────────────────────

    /// <summary>
    /// The application's system tray icon. Set during app configuration
    /// or at any point during the app lifecycle.
    /// </summary>
    public static TrayIcon? Tray { get; set; }

    /// <summary>
    /// Hides the application window and keeps the process running
    /// with only the tray icon visible.
    /// </summary>
    public static void MinimizeToTray()
    {
        if (OperatingSystem.IsWindows())
        {
            nativeWindow?.Hide();
        }
        else if (OperatingSystem.IsMacOS())
        {
            nativeCocoaWindow?.Hide();
        }
        else if (OperatingSystem.IsLinux())
        {
            nativeLinuxWindow?.Hide();
            nativeLinuxWaylandWindow?.Hide();
        }
        else
        {
            throw new PlatformNotSupportedException("MinimizeToTray is only supported on Windows, macOS, and Linux.");
        }
    }

    // ── Hotkeys ──────────────────────────────────────────────────────

    /// <summary>
    /// Global hotkey registration. Hotkeys fire even when the app
    /// does not have focus.
    /// </summary>
    public static AppHotkeys Hotkeys { get; } = new();

    // ── Screens ──────────────────────────────────────────────────────

    /// <summary>Monitors and the mouse cursor position.</summary>
    public static AppScreens Screens { get; } = new();

    // ── Undo/Redo ────────────────────────────────────────────────────

    private static UndoStack? activeUndoStack;

    /// <summary>
    /// Registers the application's primary undo stack. This enables:
    /// <list type="bullet">
    /// <item>Global Ctrl+Z (undo) and Ctrl+Shift+Z (redo) keyboard shortcuts</item>
    /// <item>MCP cascade_undo and cascade_redo tools for AI assistants</item>
    /// <item>Screen reader announcements for undo/redo operations</item>
    /// </list>
    /// </summary>
    /// <param name="stack">The undo stack to register. Pass null to unregister.</param>
    public static void RegisterUndoStack(UndoStack? stack)
    {
        activeUndoStack = stack;
    }

    /// <summary>
    /// Returns the currently registered undo stack, or null if none is registered.
    /// </summary>
    internal static UndoStack? ActiveUndoStack => activeUndoStack;

    /// <summary>
    /// The currently active FrameOrchestrator (set during Run*). Used by DevTools.
    /// </summary>
    internal static FrameOrchestrator? ActiveOrchestrator => activeOrchestrator;

    /// <summary>
    /// Performs an undo operation on the active undo stack.
    /// Announces the action to screen readers.
    /// </summary>
    /// <returns>True if an undo was performed, false if no stack or nothing to undo.</returns>
    internal static bool PerformUndo()
    {
        var stack = activeUndoStack;
        if (stack is null || !stack.CanUndo)
        {
            return false;
        }

        var description = stack.UndoDescription;
        stack.Undo();
        Accessibility.Announce($"Undo: {description}");
        return true;
    }

    /// <summary>
    /// Performs a redo operation on the active undo stack.
    /// Announces the action to screen readers.
    /// </summary>
    /// <returns>True if a redo was performed, false if no stack or nothing to redo.</returns>
    internal static bool PerformRedo()
    {
        var stack = activeUndoStack;
        if (stack is null || !stack.CanRedo)
        {
            return false;
        }

        var description = stack.RedoDescription;
        stack.Redo();
        Accessibility.Announce($"Redo: {description}");
        return true;
    }

    // ── Lifecycle ────────────────────────────────────────────────────

    /// <summary>
    /// Starts the application event loop with the specified root component
    /// and configuration.
    /// </summary>
    /// <typeparam name="TRoot">The root component type for the app shell.</typeparam>
    /// <param name="configure">Configuration callback invoked before the window is shown.</param>
    public static void Run<TRoot>(Action<AppConfig>? configure = null) where TRoot : Component, new()
    {
        Args.SetRaw(Environment.GetCommandLineArgs().Skip(1).ToArray());

        // --mcp is no longer handled by the app binary. The cascade CLI's bridge
        // performs stdio↔TCP forwarding so the app process never loads proxy
        // code or locks build outputs.
        if (Args.Has("--mcp"))
        {
            Console.Error.WriteLine(
                "The application no longer hosts the MCP proxy directly. " +
                "Run the app with CASCADE_MCP=1 and connect with: cascade mcp serve --app <name>");
            Environment.Exit(1);
            return;
        }

        var config = new AppConfig();
        configure?.Invoke(config);

        if (config.Tray != null)
        {
            Tray = config.Tray;
        }

        if (OperatingSystem.IsWindows())
        {
            RunWindows<TRoot>(config);
        }
        else if (OperatingSystem.IsMacOS())
        {
            RunMacOS<TRoot>(config);
        }
        else if (OperatingSystem.IsLinux())
        {
            RunLinux<TRoot>(config);
        }
        else
        {
            throw new PlatformNotSupportedException("Windows, macOS, and Linux are supported.");
        }
    }

    private static void OnUiThread(Action action)
    {
        if (Dispatcher.IsOnUiThread)
        {
            action();
        }
        else
        {
            Dispatcher.Post(action);
        }
    }

    /// <summary>
    /// Makes this the kind of thread the system's drag and drop, its dialogs and the clipboard need. .NET starts a program's
    /// main thread as the other kind unless Main says [STAThread], and lets it change only by way of Unknown.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void EnterWindowThreadApartment()
    {
        Thread thread = Thread.CurrentThread;
        if (thread.GetApartmentState() != ApartmentState.STA)
        {
            thread.TrySetApartmentState(ApartmentState.Unknown);
            thread.TrySetApartmentState(ApartmentState.STA);
        }
    }

    private static void RunWindows<TRoot>(AppConfig config) where TRoot : Component, new()
    {
        // Single-instance gate. If another instance is already running, forward
        // this launch's arguments to it and exit before building any UI.
        if (config.SingleInstance)
        {
            string appId = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "CascadeApp";
            var guard = new SingleInstanceGuard(appId);
            if (!guard.TryAcquireOwnership())
            {
                guard.SendToPrimary(Args.Raw);
                guard.Dispose();
                return;
            }

            singleInstanceGuard = guard;
        }

        Win32Window.EnableDpiAwareness();
        EnterWindowThreadApartment();

        var loop = new Win32MessageLoop();
        var window = new Win32Window();
        nativeWindow = window;

        string title = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "Application";
        int w = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Width : 1280;
        int h = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Height : 720;
        window.Create(title, w, h, WindowStyle.Normal);
        Window.Attach(window);
        window.TaskbarCreated = TrayIcon.ReAddAll;
        Clipboard.AttachWindow(window.Handle);

        Win32CaretSettings.Refresh();
#pragma warning disable CA2000 // disposed when the window is destroyed
        var frameClock = new Win32FrameClock(window.Handle);
#pragma warning restore CA2000
        var orchestrator = new FrameOrchestrator(
            requestFrame: () => frameClock.Start(),
            cancelFrame:  () => frameClock.Stop());
        orchestrator.ScheduleWake = frameClock.WakeAt;
        orchestrator.CancelWake = frameClock.CancelWake;
        orchestrator.SetFramePace = frameClock.SetPace;
        orchestrator.FrameClockCounters = () => (frameClock.PostedFrames, frameClock.PostedWakes);
        orchestrator.WindowStateProvider = () => window.IsFullScreen ? WindowState.FullScreen
            : window.IsMinimized ? WindowState.Minimized
            : window.IsMaximized ? WindowState.Maximized
            : WindowState.Normal;
        orchestrator.DisplaySizeProvider = () =>
        {
            var monitor = window.GetMonitorInfo().MonitorArea;
            return monitor.Width > 0 ? new Size(monitor.Width, monitor.Height) : null;
        };

        // Wire the GPU backend. Etch is the default renderer — a windowed app always
        // needs one, and forgetting to opt in used to open a blank, non-rendering
        // window. config.UseEtch() is therefore optional (kept for back-compat).
        var gpu = config.BackendProvider ?? new EtchBackendProvider();
        window.VisibilityChanged = visible =>
        {
            if (visible)
            {
                gpu.ResumeSurface();
            }
            else
            {
                gpu.SuspendSurface();
            }
            orchestrator.SetSuspended(!visible);
        };
        gpu.GpuPreference = config.Gpu;
        uint pixelWidth = 0;
        uint pixelHeight = 0;

        {
            activeBackendProvider = gpu;

            // GPU surface must be at physical pixel dimensions for crisp rendering.
            // Layout uses logical coordinates (physical / DpiScale).
            var physicalSize = window.PhysicalClientSize;
            pixelWidth = (uint)physicalSize.Width;
            pixelHeight = (uint)physicalSize.Height;

            gpu.CreateSurface(window.Handle, pixelWidth, pixelHeight);

            orchestrator.RenderBackend = gpu.Backend;
            orchestrator.PixelRatio = window.DpiScale;

            // Apply the configured theme via ThemeSwitcher (FrameOrchestrator.Theme
            // reads from ThemeSwitcher.Current, so we must Apply() first).
            var appliedTheme = config.Theme ?? new FluentTheme();
            if (appliedTheme.Mode == ThemeMode.System && config.ThemeMode != ThemeMode.System)
            {
                appliedTheme = appliedTheme.WithMode(config.ThemeMode);
            }

            {
                ThemeSwitcher.Apply(appliedTheme);
                if (appliedTheme.Mode != ThemeMode.System)
                {
                    ThemeSwitcher.SetDarkMode(appliedTheme.Mode == ThemeMode.Dark);
                }

                window.SetDarkTitleBar(ThemeSwitcher.IsDarkMode);
            }

            orchestrator.BeginFrameCallback = () =>
            {
                return gpu.BeginFrame(pixelWidth, pixelHeight);
            };
            orchestrator.PresentFrameCallback = (frameHandle, baseColor) =>
            {
                gpu.PresentFrame(frameHandle, baseColor);
            };
            orchestrator.EndFrameCallback = frameHandle =>
            {
                gpu.EndFrame(frameHandle);
            };
        }

        // Another theme, or the same one gone dark: the title bar and everything in the window follow.
        using IDisposable themeSubscription = ThemeSwitcher.Subscribe(() => OnUiThread(() =>
        {
            window.SetDarkTitleBar(ThemeSwitcher.IsDarkMode);
            orchestrator.HandleThemeChanged();
        }));

        window.Destroyed = () =>
        {
            frameClock.Dispose();
            orchestrator.Dispose();
            gpu.Dispose();
            loop.Quit(0);
        };

        window.SizeChanged = (width, height) =>
        {
            pixelWidth = (uint)width;
            pixelHeight = (uint)height;
            gpu.ResizeSurface(pixelWidth, pixelHeight);

            float scale = window.DpiScale;
            orchestrator.HandleResize(width / scale, height / scale);
        };

        window.DpiChanged = (newDpi) =>
        {
            orchestrator.PixelRatio = window.DpiScale;
        };

        window.FilesDropped = (files) =>
        {
            // Where the pointer is, as a program run as administrator is told no more than the files.
            Point at = window.PointerPosition;
            var dropped = Win32DragDrop.Describe(files, withSizes: true);
            orchestrator.Input.OsDragOver(dropped, at.X, at.Y);
            if (!orchestrator.Input.OsDrop(dropped))
            {
                filesDroppedHandler?.Invoke(files);
            }
        };

        // Primary instance: when a second launch forwards its arguments, surface
        // this window and hand the arguments to the app on the UI thread.
        singleInstanceGuard?.StartListening(args =>
            Dispatcher.Post(() =>
            {
                window.ShowAndActivate();
                secondInstanceHandler?.Invoke(args);
            }));

        window.SystemKeyHandled = () => orchestrator.Input.TakeSystemKeyHandled();
        window.MessageReceived = (msg, wParam, lParam) =>
        {
            if (msg == Win32.WM_PAINT)
            {
                // The GDI (CPU) path redraws the uncovered client area from its last frame.
                gpu.RepaintWindow();
            }
            else if (msg == Win32.WM_DISPATCH)
            {
                loop.HandleDispatchMessage();
            }
            else if (msg == Win32.WM_FRAME)
            {
                try
                {
                    if (wParam == Win32FrameClock.TimedWakeParam)
                    {
                        orchestrator.TickFromWake();
                    }
                    else if (orchestrator.IsFrameRequested)
                    {
                        orchestrator.Tick();
                    }
                }
                finally
                {
                    frameClock.FrameHandled();
                }
            }
            else if (msg is Win32.WM_SETTINGCHANGE or Win32.WM_SYSCOLORCHANGE)
            {
                // The caret blink rate or timeout may have changed; a blinking caret picks it up on its next frame.
                Win32CaretSettings.Refresh();
                ThemeSwitcher.FollowSystem();
                window.FollowTextScale();
                orchestrator.Input.RequestRepaint?.Invoke();
            }
            else if (msg == Win32.WM_HOTKEY)
            {
                Hotkeys.HandleHotkeyMessage((int)wParam);
            }
            else if (msg == Win32.WM_CLIPBOARDUPDATE)
            {
                Clipboard.NotifyClipboardChanged();
            }
            else if (msg == Win32.WM_ACTIVATE)
            {
                // Key-ups while another app has focus never reach us: re-read the modifiers on
                // activation and report none on deactivation.
                bool active = Win32.LoWord((nint)wParam) != Win32.WA_INACTIVE;
                Keyboard.Observe(active ? Win32Input.GetAsyncModifierKeys() : ModifierKeys.None);
                if (active)
                {
                    orchestrator.Input.RestartCaretBlink();
                }
                else
                {
                    // Menus close when the window loses activation, as native menus do.
                    orchestrator.Input.HandleWindowDeactivation();
                }
            }
            else if (msg == Win32.WM_TRAYICON)
            {
                TrayIcon.HandleTrayMessage(wParam, lParam);
            }
            else
            {
                DispatchInputMessage(orchestrator.Input, msg, wParam, lParam, window.DpiScale, window.Handle);
            }
        };

        loop.Window = window;
        Dispatcher.Initialize(loop);
        SynchronizationContext.SetSynchronizationContext(new CascadeSynchronizationContext());

        // Mount the root component after the window and dispatcher are ready
        var clientBounds = window.ClientBounds;
        activeOrchestrator = orchestrator;
        orchestrator.MountRoot<TRoot>((float)clientBounds.Width, (float)clientBounds.Height);

        // Wire cursor change callback so InputDispatcher can request resize cursors
        orchestrator.Input.RequestCursorChange = kind => window.SetCursorOverride(kind);
        orchestrator.Input.BeginWindowDrag = window.BeginDrag;
        orchestrator.Input.RequestPointerCapture = window.SetPointerCapture;

        // Files from other programs, and ours to them. Without it the window still takes files, by WM_DROPFILES.
        var dragDrop = Win32DragDrop.Attach(window.Handle, () => orchestrator.Input, () => window.DpiScale,
            () => filesDroppedHandler is not null, files => filesDroppedHandler?.Invoke(files));
        orchestrator.Input.RequestOsDrag = dragDrop is null ? null : dragDrop.Run;

        // Screen readers: answer WM_GETOBJECT with the window's UI Automation tree. Nothing is
        // built until assistive technology first asks; see UiaProvider.
        var accessibility = new UiaProvider();
        accessibility.Initialize(window.Handle);
        accessibility.Attach(new UiaContext(
            new Win32UiaHost(window),
            page:     () => orchestrator.RootHost?.RenderedTree,
            input:    () => orchestrator.Input,
            viewport: () => new Size(orchestrator.WindowWidth, orchestrator.WindowHeight)));
        AccessibilityTreeBuilder.SetPlatformBridge(accessibility);
        window.GetObjectRequested = accessibility.HandleGetObject;
        window.SessionEnding = RunSessionEndingHandlers;
        var onDestroyed = window.Destroyed;
        window.Destroyed = () =>
        {
            dragDrop?.Detach();
            AccessibilityTreeBuilder.SetPlatformBridge(null);
            accessibility.Shutdown();
            onDestroyed?.Invoke();
        };

        // Start MCP server — every Cascade app is an MCP server.
        // AI agents and DevTools connect via TCP loopback.
        var mcpHost = new DevTools.McpHost(title);
        mcpHost.Start();

        // Open the hot-reload pipe when launched by `cascade run --watch` (no-op otherwise).
        Core.Internal.HotReloadHost.StartIfRequested();

        Tray?.Show();

        // Tray/hotkey apps start hidden: ShowOnStartup = false, or minimized with HideOnMinimize.
        bool startHidden = !Window.ShowOnStartup || (config.StartMinimized && Window.HideOnMinimize);
        if (startHidden)
        {
            // The window exists (hotkeys, tray and clipboard monitoring need it) but stays hidden,
            // and renders nothing until it is first shown (no WM_SHOWWINDOW arrives before then).
            orchestrator.SetSuspended(true);
            gpu.SuspendSurface();
        }
        else if (config.StartMinimized)
        {
            window.ShowMinimized();
        }
        else
        {
            window.Show(activate: config.ActivateOnStartup);
        }

        loop.Run();

        RunShutdownHandlers();

        AccessibilityTreeBuilder.SetPlatformBridge(null);
        accessibility.Shutdown();

        mcpHost.Dispose();

        // Remove the tray icon now; otherwise it lingers until the user hovers over it.
        Tray?.Dispose();
        frameClock.Dispose();
        orchestrator.Dispose();
        gpu.Dispose();
        loop.Dispose();
        window.Dispose();
        singleInstanceGuard?.Dispose();
        singleInstanceGuard = null;
        nativeWindow = null;
        Dispatcher.messageLoop = null;
    }

    private static void RunMacOS<TRoot>(AppConfig config) where TRoot : Component, new()
    {
        var loop = new CocoaRunLoop();
        loop.Initialize();
        var window = new CocoaWindow();
        nativeCocoaWindow = window;

        string title = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "Application";
        int w = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Width : 1280;
        int h = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Height : 720;
        window.Create(title, w, h, WindowStyle.Normal);

        var orchestrator = new FrameOrchestrator(
            requestFrame: () => loop.StartFrameTimer(16),
            cancelFrame:  () => loop.StopFrameTimer());
        orchestrator.WindowStateProvider = () => window.IsMinimized ? WindowState.Minimized
            : window.IsMaximized ? WindowState.Maximized
            : WindowState.Normal;

        window.Destroyed = () =>
        {
            orchestrator.Dispose();
            loop.Quit(0);
        };

        Dispatcher.Initialize(loop);
        SynchronizationContext.SetSynchronizationContext(new CascadeSynchronizationContext());
        CocoaClipboard.Initialize();

        orchestrator.MountRoot<TRoot>(w, h);

        var mcpHost = new DevTools.McpHost(title);
        mcpHost.Start();

        // Open the hot-reload pipe when launched by `cascade run --watch` (no-op otherwise).
        Core.Internal.HotReloadHost.StartIfRequested();

        if (config.StartMinimized)
        {
            window.ShowMinimized();
        }
        else
        {
            window.Show();
        }

        loop.Run();

        RunShutdownHandlers();

        mcpHost.Dispose();

        orchestrator.Dispose();
        loop.Dispose();
        window.Dispose();
        nativeCocoaWindow = null;
        Dispatcher.cocoaLoop = null;
    }

    private static void RunLinux<TRoot>(AppConfig config) where TRoot : Component, new()
    {
        DisplayServer displayServer = DisplayServerDetector.Detect();
        var loop = new LinuxEventLoop(displayServer);

        // Linux uses epoll_wait timeout for frame pacing — no explicit start/stop timer.
        // The orchestrator's requestFrame/cancelFrame are no-ops; frames come from the
        // event loop's built-in 16ms cadence.
        var orchestrator = new FrameOrchestrator(
            requestFrame: () => { },
            cancelFrame:  () => { });

        string title = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "Application";
        int w = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Width : 1280;
        int h = config.WindowSize.HasValue ? (int)config.WindowSize.Value.Height : 720;

        nint x11Display = 0;
        nint waylandDisplay = 0;

        if (displayServer == DisplayServer.X11)
        {
            x11Display = X11Interop.XOpenDisplay(0);
            if (x11Display == 0)
            {
                throw new InvalidOperationException("Failed to open X11 display.");
            }

            var window = new X11Window();
            nativeLinuxWindow = window;
            window.Create(x11Display, title, w, h, WindowStyle.Normal);
            orchestrator.WindowStateProvider = () => window.IsMinimized ? WindowState.Minimized
                : window.IsMaximized ? WindowState.Maximized
                : WindowState.Normal;

            window.Destroyed = () =>
            {
                orchestrator.Dispose();
                loop.Quit(0);
            };

            loop.Initialize(x11Display, 0);
            LinuxClipboard.Initialize(x11Display, window.Handle, displayServer);
        }
        else if (displayServer == DisplayServer.Wayland)
        {
            waylandDisplay = WaylandInterop.wl_display_connect(0);
            if (waylandDisplay == 0)
            {
                throw new InvalidOperationException("Failed to connect to Wayland display.");
            }

            var window = new WaylandWindow();
            nativeLinuxWaylandWindow = window;
            window.Create(waylandDisplay, title, w, h, WindowStyle.Normal);
            orchestrator.WindowStateProvider = () => window.IsMinimized ? WindowState.Minimized
                : window.IsMaximized ? WindowState.Maximized
                : WindowState.Normal;

            window.Destroyed = () =>
            {
                orchestrator.Dispose();
                loop.Quit(0);
            };

            loop.Initialize(0, waylandDisplay);
            LinuxClipboard.Initialize(0, 0, displayServer);
        }
        else
        {
            throw new InvalidOperationException("No display server detected. Ensure DISPLAY or WAYLAND_DISPLAY is set.");
        }

        Dispatcher.Initialize(loop);
        SynchronizationContext.SetSynchronizationContext(new CascadeSynchronizationContext());

        orchestrator.MountRoot<TRoot>(w, h);

        var mcpHost = new DevTools.McpHost(title);
        mcpHost.Start();

        // Open the hot-reload pipe when launched by `cascade run --watch` (no-op otherwise).
        Core.Internal.HotReloadHost.StartIfRequested();

        if (config.StartMinimized)
        {
            nativeLinuxWindow?.Minimize();
        }
        else
        {
            nativeLinuxWindow?.Show();
            nativeLinuxWaylandWindow?.Show();
        }

        loop.Run();

        RunShutdownHandlers();

        mcpHost.Dispose();

        orchestrator.Dispose();
        nativeLinuxWindow?.Dispose();
        nativeLinuxWaylandWindow?.Dispose();
        loop.Dispose();

        if (x11Display != 0)
        {
            _ = X11Interop.XCloseDisplay(x11Display);
        }

        if (waylandDisplay != 0)
        {
            WaylandInterop.wl_display_disconnect(waylandDisplay);
        }

        nativeLinuxWindow = null;
        nativeLinuxWaylandWindow = null;
        Dispatcher.linuxLoop = null;
    }



    /// <summary>
    /// True while <see cref="Run{TRoot}"/> is running the app's event loop.
    /// </summary>
    public static bool IsRunning => Dispatcher.IsInitialized;

    /// <summary>
    /// Initiates a clean shutdown of the application: the event loop ends, then the
    /// <see cref="OnShutdown"/> handlers run. Safe to call from any thread.
    /// </summary>
    /// <param name="exitCode">The process exit code. Default: 0.</param>
    public static void Exit(int exitCode = 0)
    {
        // The Win32 quit message goes to the calling thread's queue, so from another thread it
        // never reached the loop and the app kept running.
        if (Dispatcher.IsInitialized && !Dispatcher.IsOnUiThread)
        {
            Dispatcher.Post(() => { Exit(exitCode); });
            return;
        }
        if (Dispatcher.messageLoop is not null)
        {
            Dispatcher.messageLoop.Quit(exitCode);
        }
        else if (Dispatcher.cocoaLoop is not null)
        {
            Dispatcher.cocoaLoop.Quit(exitCode);
        }
        else if (Dispatcher.linuxLoop is not null)
        {
            Dispatcher.linuxLoop.Quit(exitCode);
        }
        else
        {
            throw new InvalidOperationException("App is not running. Call App.Run first.");
        }
    }

    /// <summary>
    /// Registers a handler to run when the application is about to exit.
    /// The framework waits up to 5 seconds for async shutdown handlers
    /// before forcing exit.
    /// </summary>
    /// <param name="handler">Async shutdown handler.</param>
    public static void OnShutdown(Func<Task> handler)
    {
        shutdownHandlers.Add(handler);
    }

    /// <summary>
    /// Registers a handler to run on the UI thread when the user signs out or the computer shuts down
    /// while the application runs. The system ends the process as soon as the handlers return, or after
    /// about five seconds, and neither closes the window nor runs <see cref="OnShutdown"/>: save what must not be lost, and nothing else.
    /// Only raised on Windows.
    /// </summary>
    /// <param name="handler">What to do before the process ends. It cannot wait for asynchronous work.</param>
    public static void OnSessionEnding(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        sessionEndingHandlers.Add(handler);
    }

    /// <summary>Runs every handler, also when one before it fails.</summary>
#pragma warning disable CA1031 // Whatever is wrong with one handler, those after it have something to save too.
    internal static void RunSessionEndingHandlers()
    {
        foreach (Action handler in sessionEndingHandlers.ToArray())
        {
            try
            {
                handler();
            }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.TraceError($"A handler of the end of the session failed: {exception}");
            }
        }
    }
#pragma warning restore CA1031

    /// <summary>
    /// Registers a handler invoked when a second instance of this application
    /// is launched and single-instance mode is enabled. The second instance
    /// passes its command-line arguments and then exits.
    /// </summary>
    /// <param name="handler">Handler receiving the second instance's command-line arguments.</param>
    public static void OnSecondInstanceLaunched(Action<string[]> handler)
    {
        secondInstanceHandler = handler;
    }

    /// <summary>
    /// Registers a handler invoked when the app receives a deep link URL
    /// from a registered protocol handler.
    /// </summary>
    /// <param name="handler">Handler receiving the deep link URI.</param>
    public static void OnDeepLink(Action<Uri> handler)
    {
        deepLinkHandler = handler;
    }

    /// <summary>
    /// Registers a handler invoked when the user drags one or more files from the
    /// OS file manager (e.g. Windows Explorer) and drops them onto the app window.
    /// The handler receives the absolute paths of the dropped files.
    /// </summary>
    /// <param name="handler">Handler receiving the dropped file paths.</param>
    public static void OnFilesDropped(Action<string[]> handler)
    {
        filesDroppedHandler = handler;
    }

    // ── Arguments ────────────────────────────────────────────────────

    /// <summary>
    /// Parsed command-line arguments. Available after <see cref="Run{TRoot}"/>.
    /// </summary>
    public static AppArgs Args { get; } = new();

    // ── Multi-Window ─────────────────────────────────────────────────

    /// <summary>
    /// Opens a secondary window with its own component tree.
    /// </summary>
    /// <typeparam name="TRoot">The root component type for the new window.</typeparam>
    /// <param name="title">The window title.</param>
    /// <param name="size">The initial window size.</param>
    /// <param name="position">The initial window position.</param>
    /// <param name="style">The window style.</param>
    public static Task<SecondaryWindow> OpenWindowAsync<TRoot>(
        string? title = null,
        Size? size = null,
        WindowPosition? position = null,
        WindowStyle style = WindowStyle.Normal) where TRoot : Component, new()
    {
        string windowTitle = title ?? System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "Window";
        int width = size.HasValue ? (int)size.Value.Width : 800;
        int height = size.HasValue ? (int)size.Value.Height : 600;

        if (OperatingSystem.IsWindows())
        {
            var win32Window = new Win32Window();
            win32Window.Create(windowTitle, width, height, style);
            var secondary = new SecondaryWindow(win32Window);
            win32Window.Show();
            return Task.FromResult(secondary);
        }
        else if (OperatingSystem.IsMacOS())
        {
            var cocoaWindow = new CocoaWindow();
            cocoaWindow.Create(windowTitle, width, height, style);
            var secondary = new SecondaryWindow(cocoaWindow);
            cocoaWindow.Show();
            return Task.FromResult(secondary);
        }
        else if (OperatingSystem.IsLinux())
        {
            DisplayServer displayServer = DisplayServerDetector.Detect();
            if (displayServer == DisplayServer.X11 && nativeLinuxWindow is not null)
            {
                nint display = nativeLinuxWindow.Display;
                var x11Window = new X11Window();
                x11Window.Create(display, windowTitle, width, height, style);
                var secondary = new SecondaryWindow(x11Window);
                x11Window.Show();
                return Task.FromResult(secondary);
            }
            else if (displayServer == DisplayServer.Wayland && nativeLinuxWaylandWindow is not null)
            {
                nint display = nativeLinuxWaylandWindow.Display;
                var waylandWindow = new WaylandWindow();
                waylandWindow.Create(display, windowTitle, width, height, style);
                var secondary = new SecondaryWindow(waylandWindow);
                waylandWindow.Show();
                return Task.FromResult(secondary);
            }
            else
            {
                throw new InvalidOperationException("OpenWindowAsync on Linux requires an active display connection. Call App.Run first.");
            }
        }
        else
        {
            throw new PlatformNotSupportedException("OpenWindowAsync is only supported on Windows, macOS, and Linux.");
        }
    }

    // ── Utilities ────────────────────────────────────────────────────

    /// <summary>
    /// Opens a URL in the user's default browser.
    /// </summary>
    /// <param name="url">The URL to open.</param>
    public static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    // ── Private Helpers ───────────────────────────────────────────────

    private static void DispatchInputMessage(InputDispatcher input, uint msg, nuint wParam, nint lParam, float dpiScale, nint hWnd)
    {
        // Mouse events
        var mouseEvent = Win32Input.ProcessMouseMessage(msg, wParam, lParam, dpiScale);
        if (mouseEvent != null)
        {
            input.HandleMouseEvent(mouseEvent);
            return;
        }

        // Scroll events
        var scrollEvent = Win32Input.ProcessScrollMessage(msg, wParam, lParam, dpiScale, hWnd);
        if (scrollEvent != null)
        {
            input.HandleScrollEvent(scrollEvent);
            return;
        }

        // Mouse side buttons: delivered as the Back / Forward keys.
        if (Win32Input.ProcessXButtonMessage(msg, wParam) is { } sideButton)
        {
            input.HandleKeyEvent(sideButton);
            return;
        }

        // Keyboard events
        var keyEvent = Win32Input.ProcessKeyMessage(msg, wParam, lParam);
        if (keyEvent != null)
        {
            input.HandleKeyEvent(keyEvent);
            return;
        }

        // Character input (WM_CHAR)
        var charEvent = Win32Input.ProcessCharMessage(msg, wParam, lParam);
        if (charEvent != null)
        {
            input.HandleKeyEvent(charEvent);
        }
    }

#pragma warning disable CA1031 // Shutdown infrastructure intentionally catches all exceptions to ensure clean exit
    private static void RunShutdownHandlers()
    {
        if (shutdownHandlers.Count == 0)
        {
            return;
        }

        try
        {
            Task.WhenAll(shutdownHandlers.Select(h => h())).Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception)
        {
            // Shutdown handlers failed or timed out — proceed with exit.
        }
    }
#pragma warning restore CA1031
}

/// <summary>
/// Provides window management operations for the primary application window.
/// </summary>
public sealed class AppWindow
{
    private readonly Func<Win32Window?> getWin32Window;
    private readonly Func<CocoaWindow?> getCocoaWindow;
    private readonly Func<X11Window?> getX11Window;
    private readonly Func<WaylandWindow?> getWaylandWindow;

    internal AppWindow()
    {
        getWin32Window    = () => App.nativeWindow;
        getCocoaWindow    = () => App.nativeCocoaWindow;
        getX11Window      = () => App.nativeLinuxWindow;
        getWaylandWindow  = () => App.nativeLinuxWaylandWindow;
    }

    internal AppWindow(Func<Win32Window?> getWin32Window)
    {
        this.getWin32Window = getWin32Window;
        getCocoaWindow      = () => null;
        getX11Window        = () => null;
        getWaylandWindow    = () => null;
    }

    internal AppWindow(Func<CocoaWindow?> getCocoaWindow)
    {
        getWin32Window      = () => null;
        this.getCocoaWindow = getCocoaWindow;
        getX11Window        = () => null;
        getWaylandWindow    = () => null;
    }

    internal AppWindow(Func<X11Window?> getX11Window)
    {
        getWin32Window       = () => null;
        getCocoaWindow       = () => null;
        this.getX11Window    = getX11Window;
        getWaylandWindow     = () => null;
    }

    internal AppWindow(Func<WaylandWindow?> getWaylandWindow)
    {
        getWin32Window         = () => null;
        getCocoaWindow         = () => null;
        getX11Window           = () => null;
        this.getWaylandWindow  = getWaylandWindow;
    }

    /// <summary>
    /// The window's HWND on Windows, for a system service that wants one (the media controls, a file dialog of
    /// another library). Zero elsewhere, and before the window exists or after it is gone.
    /// </summary>
    public nint NativeHandle => getWin32Window()?.Handle ?? 0;

    // ── State ────────────────────────────────────────────────────────

    /// <summary>Whether the window is currently maximized. Reactive.</summary>
    public bool IsMaximized
    {
        get
        {
            return getWin32Window()?.IsMaximized
                ?? getCocoaWindow()?.IsMaximized
                ?? getX11Window()?.IsMaximized
                ?? getWaylandWindow()?.IsMaximized
                ?? false;
        }
    }

    /// <summary>Whether the window is currently minimized. Reactive.</summary>
    public bool IsMinimized
    {
        get
        {
            return getWin32Window()?.IsMinimized
                ?? getCocoaWindow()?.IsMinimized
                ?? getX11Window()?.IsMinimized
                ?? getWaylandWindow()?.IsMinimized
                ?? false;
        }
    }

    /// <summary>The current window position and size in logical pixels.</summary>
    public Rect Bounds
    {
        get
        {
            return getWin32Window()?.Bounds
                ?? getCocoaWindow()?.Bounds
                ?? getX11Window()?.Bounds
                ?? getWaylandWindow()?.ClientBounds
                ?? default;
        }
    }

    /// <summary>
    /// The window rect in physical pixels, in the virtual-desktop coordinates <see cref="ScreenInfo"/>
    /// uses — the unit to save a window position in, since with per-monitor DPI there is no logical
    /// space shared by all monitors. Restore it with <see cref="SetScreenPosition"/>. Windows only.
    /// </summary>
    public Rect ScreenBounds => getWin32Window()?.ScreenBounds ?? default;

    /// <summary>
    /// The smallest client size, in logical pixels, the user can resize the window to (scaled with
    /// the monitor's DPI). Null (the default) means no limit. Windows only.
    /// </summary>
    public Size? MinimumSize
    {
        get => minimumSize;
        set
        {
            minimumSize = value;
            getWin32Window()?.SetMinimumSize(value?.Width ?? 0, value?.Height ?? 0);
        }
    }

    /// <summary>The current client area size in logical pixels.</summary>
    public Rect ClientBounds
    {
        get
        {
            return getWin32Window()?.ClientBounds
                ?? getCocoaWindow()?.ClientBounds
                ?? getX11Window()?.ClientBounds
                ?? getWaylandWindow()?.ClientBounds
                ?? default;
        }
    }

    /// <summary>
    /// The window's title: what the title bar, taskbar button and Alt+Tab show. Defaults to the
    /// app's assembly name; set it to name what the window shows (a document, a photo).
    /// </summary>
    public string Title
    {
        get
        {
            return getWin32Window()?.GetTitle()
                ?? getCocoaWindow()?.GetTitle()
                ?? getX11Window()?.GetTitle()
                ?? getWaylandWindow()?.GetTitle()
                ?? "";
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            getWin32Window()?.SetTitle(value);
            getCocoaWindow()?.SetTitle(value);
            getX11Window()?.SetTitle(value);
            getWaylandWindow()?.SetTitle(value);
        }
    }

    /// <summary>
    /// Whether the window fills its monitor with no frame, above the taskbar — for media, slides,
    /// games. Turning it off puts the window back exactly as it was, maximized or not. Windows only.
    /// </summary>
    public bool IsFullScreen
    {
        get => getWin32Window()?.IsFullScreen ?? false;
        set => getWin32Window()?.SetFullScreen(value);
    }

    /// <summary>Enters or leaves <see cref="IsFullScreen"/>.</summary>
    public void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

    private WindowChrome? chrome;
    private Size? minimumSize;
    private bool resizable = true;
    private bool alwaysOnTop;
    private float opacity = 1.0f;
    private bool showInTaskbar = true;
    private TaskbarProgress? taskbarProgress;
    private IReadOnlyList<TaskbarButton> taskbarButtons = [];
    private readonly Win32TaskbarButtons nativeTaskbarButtons = new();

    /// <summary>
    /// The window chrome. <see cref="WindowChrome.None"/> makes the window frameless: no title bar or
    /// borders, keeping the system shadow and (Windows 11) rounded corners; move it with
    /// <see cref="BeginDrag"/>. Other chrome content is not rendered yet — only <c>None</c> changes
    /// the window. Windows only.
    /// </summary>
    public WindowChrome? Chrome
    {
        get => chrome;
        set
        {
            chrome = value;
            ApplyChrome(getWin32Window());
        }
    }

    /// <summary>
    /// Whether the user can resize (and maximize) the window. Default: true. A frameless window keeps
    /// resize grips at its edges only while this is true.
    /// </summary>
    public bool Resizable
    {
        get => resizable;
        set
        {
            resizable = value;
            ApplyChrome(getWin32Window());
        }
    }

    /// <summary>Whether the window always appears above other windows.</summary>
    public bool AlwaysOnTop
    {
        get => alwaysOnTop;
        set
        {
            alwaysOnTop = value;
            getWin32Window()?.SetAlwaysOnTop(value);
        }
    }

    /// <summary>
    /// The opacity of the entire window (0.0–1.0). Uses platform-specific
    /// layered window support (DWM on Windows, NSWindow.alphaValue on macOS).
    /// </summary>
    public float Opacity
    {
        get => opacity;
        set
        {
            opacity = value;
            getWin32Window()?.SetOpacity(value);
        }
    }

    /// <summary>
    /// Whether the window has a taskbar button and an Alt+Tab entry. Default: true. Windows only.
    /// </summary>
    public bool ShowInTaskbar
    {
        get => showInTaskbar;
        set
        {
            showInTaskbar = value;
            getWin32Window()?.SetShowInTaskbar(value);
        }
    }

    /// <summary>
    /// Whether the window is shown when the app starts. Set it to false (before or during
    /// <c>App.Run</c> configuration) for an app that starts in the tray or waits for a hotkey.
    /// </summary>
    public bool ShowOnStartup { get; set; } = true;

    /// <summary>
    /// When true, minimizing hides the window (leaving the tray icon) instead of minimizing to the
    /// taskbar.
    /// </summary>
    public bool HideOnMinimize { get; set; }

    /// <summary>
    /// When true, the close button hides the window instead of exiting. The app keeps running (in
    /// the tray); exit with <see cref="ForceClose"/>.
    /// </summary>
    public bool HideOnClose { get; set; }

    /// <summary>
    /// Called when the user asks to close the window (close button, Alt+F4, <see cref="Close"/>).
    /// Return <see cref="CloseResult.Handled"/> to keep the window open. Runs before
    /// <see cref="HideOnClose"/>.
    /// </summary>
    public Func<CloseResult>? OnCloseRequested { get; set; }

    /// <summary>Raised when the window becomes the active (foreground) window.</summary>
    public event Action? Activated;

    /// <summary>
    /// Raised when the window stops being the active window — the user clicked another window or
    /// switched apps. Launcher-style windows hide themselves here.
    /// </summary>
    public event Action? Deactivated;

    /// <summary>Whether the window is currently shown (not hidden).</summary>
    public bool IsVisible => getWin32Window()?.IsVisible ?? false;

    /// <summary>Whether the window is the active (foreground) window.</summary>
    public bool IsActive => getWin32Window()?.IsForeground ?? false;

    /// <summary>
    /// Taskbar button progress indicator. Windows only; set it to null or
    /// <see cref="UI.TaskbarProgress.None"/> to clear it.
    /// </summary>
    public TaskbarProgress? TaskbarProgress
    {
        get => taskbarProgress;
        set
        {
            taskbarProgress = value;
            if (OperatingSystem.IsWindows())
            {
                Win32TaskbarProgress.Apply(getWin32Window()?.Handle ?? 0, value);
            }
        }
    }

    /// <summary>
    /// Up to seven buttons under the picture of the window that the taskbar shows. Set the list again to
    /// change them; an empty one takes them away. Windows only.
    /// </summary>
    public IReadOnlyList<TaskbarButton> TaskbarButtons
    {
        get => taskbarButtons;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count > Win32TaskbarButtons.Most)
            {
                throw new ArgumentException($"The taskbar has room for {Win32TaskbarButtons.Most} buttons.", nameof(value));
            }
            taskbarButtons = value;
            if (OperatingSystem.IsWindows())
            {
                nativeTaskbarButtons.Show(getWin32Window()?.Handle ?? 0, value);
            }
        }
    }

    // ── Native wiring ────────────────────────────────────────────────

    /// <summary>Applies the configured state to a just-created window and hooks its events.</summary>
    internal void Attach(Win32Window window)
    {
        ApplyChrome(window);
        if (minimumSize is { } min)
        {
            window.SetMinimumSize(min.Width, min.Height);
        }
        if (alwaysOnTop)
        {
            window.SetAlwaysOnTop(true);
        }
        if (opacity < 1.0f)
        {
            window.SetOpacity(opacity);
        }
        if (!showInTaskbar)
        {
            window.SetShowInTaskbar(false);
        }

        window.CloseRequested = HandleCloseRequest;
        window.MinimizeRequested = () =>
        {
            if (!HideOnMinimize)
            {
                return false;
            }
            window.Hide();
            return true;
        };
        window.ActivationChanged = active => (active ? Activated : Deactivated)?.Invoke();
        window.CommandReceived = nativeTaskbarButtons.Click;
        window.SettingsChanged = () => nativeTaskbarButtons.SettingsChanged(window.Handle);
        window.TaskbarButtonCreated = () =>
        {
            nativeTaskbarButtons.TaskbarButtonCreated(window.Handle);
            if (taskbarProgress is not null)
            {
                Win32TaskbarProgress.Apply(window.Handle, taskbarProgress);
            }
        };
    }

    private void ApplyChrome(Win32Window? window)
    {
        if (window is null)
        {
            return;
        }

        bool frameless = ReferenceEquals(chrome, WindowChrome.None);
        window.SetFrameless(frameless, resizable);
        window.SetResizable(resizable);
    }

    private bool HandleCloseRequest()
    {
        if (OnCloseRequested?.Invoke() == CloseResult.Handled)
        {
            return true;
        }

        if (HideOnClose)
        {
            Hide();
            return true;
        }

        return false;
    }

    // ── Actions ──────────────────────────────────────────────────────

    /// <summary>Shows the window without activating it.</summary>
    public void Show()
    {
        getWin32Window()?.Show();
        getCocoaWindow()?.Show();
        getX11Window()?.Show();
        getWaylandWindow()?.Show();
    }

    /// <summary>Hides the window; the app keeps running (tray, hotkeys).</summary>
    public void Hide()
    {
        getWin32Window()?.Hide();
        getCocoaWindow()?.Hide();
        getX11Window()?.Hide();
        getWaylandWindow()?.Hide();
    }

    /// <summary>
    /// Shows the window (restoring it if minimized) and brings it to the foreground with keyboard
    /// focus — how a tray click or global hotkey summons the app.
    /// </summary>
    public void Activate()
    {
        getWin32Window()?.ShowAndActivate();
        getCocoaWindow()?.Show();
        getX11Window()?.Show();
        getWaylandWindow()?.Show();
    }

    /// <summary>
    /// Moves the window with the mouse as if its title bar were dragged — for frameless windows.
    /// Call from a mouse-down handler (e.g. <c>OnPointerDown</c> on a header); returns when the
    /// button is released. Windows only.
    /// </summary>
    public void BeginDrag()
    {
        if (getWin32Window() is not { } window)
        {
            return;
        }

        window.BeginDrag();
        // The move loop consumed the mouse-up, so the dispatcher never saw the release.
        App.activeOrchestrator?.Input.CancelPointerPress();
    }

    /// <summary>
    /// Centers the window in <paramref name="screen"/>'s work area — e.g.
    /// <c>App.Window.CenterOn(App.Screens.AtCursor)</c> to open on the monitor the user is looking
    /// at. Windows only.
    /// </summary>
    public void CenterOn(ScreenInfo? screen)
    {
        if (screen is not null)
        {
            getWin32Window()?.CenterOnMonitor(screen.Handle);
        }
    }

    /// <summary>Minimizes the window.</summary>
    public void Minimize()
    {
        getWin32Window()?.Minimize();
        getCocoaWindow()?.Minimize();
        getX11Window()?.Minimize();
        getWaylandWindow()?.Minimize();
    }

    /// <summary>Maximizes the window.</summary>
    public void Maximize()
    {
        getWin32Window()?.Maximize();
        getCocoaWindow()?.Maximize();
        getX11Window()?.Maximize();
        getWaylandWindow()?.Maximize();
    }

    /// <summary>Restores the window from minimized or maximized state.</summary>
    public void Restore()
    {
        getWin32Window()?.Restore();
        getCocoaWindow()?.Restore();
        getX11Window()?.Restore();
        getWaylandWindow()?.Restore();
    }

    /// <summary>
    /// Toggles between maximized and restored states.
    /// </summary>
    public void ToggleMaximize()
    {
        if (IsMaximized)
        {
            Restore();
        }
        else
        {
            Maximize();
        }
    }

    /// <summary>
    /// Requests the window to close. Triggers OnCloseRequested and may be
    /// intercepted by the application.
    /// </summary>
    public void Close()
    {
        getWin32Window()?.Close();
        getCocoaWindow()?.Close();
        getX11Window()?.Close();
        getWaylandWindow()?.Close();
    }

    /// <summary>
    /// Forces the window closed, bypassing OnCloseRequested.
    /// </summary>
    public void ForceClose()
    {
        getWin32Window()?.ForceClose();
        getCocoaWindow()?.ForceClose();
        getX11Window()?.ForceClose();
        getWaylandWindow()?.ForceClose();
    }

    /// <summary>
    /// Sets the window size in logical pixels.
    /// </summary>
    public void SetSize(float width, float height)
    {
        getWin32Window()?.SetSize(width, height);
        getCocoaWindow()?.SetSize(width, height);
        getX11Window()?.SetSize(width, height);
        getWaylandWindow()?.SetSize(width, height);
    }

    /// <summary>
    /// Sets the window position in screen coordinates.
    /// </summary>
    public void SetPosition(float x, float y)
    {
        getWin32Window()?.SetPosition(x, y);
        getCocoaWindow()?.SetPosition(x, y);
        getX11Window()?.SetPosition(x, y);
        // Wayland does not expose client-side window positioning.
    }

    /// <summary>
    /// Moves the window's top-left corner to (<paramref name="x"/>, <paramref name="y"/>) in physical
    /// pixels, virtual-desktop coordinates — the counterpart of <see cref="ScreenBounds"/>. Moving
    /// onto a monitor with a different DPI keeps the window's logical size. Windows only.
    /// </summary>
    public void SetScreenPosition(int x, int y)
    {
        getWin32Window()?.SetScreenPosition(x, y);
    }

    /// <summary>
    /// Centers the window in the work area of the monitor it is currently on (see
    /// <see cref="CenterOn"/> to choose the monitor).
    /// </summary>
    public void CenterOnScreen()
    {
        getWin32Window()?.CenterOnScreen();
        getCocoaWindow()?.CenterOnScreen();
        getX11Window()?.CenterOnScreen();
        // Wayland does not expose client-side window centering.
    }

    /// <summary>
    /// Centers the window on its parent. For the primary window, same as CenterOnScreen.
    /// </summary>
    public void CenterOnParent()
    {
        getWin32Window()?.CenterOnScreen();
        getCocoaWindow()?.CenterOnScreen();
        getX11Window()?.CenterOnScreen();
        // Wayland does not expose client-side window positioning.
    }
}

/// <summary>
/// A secondary window opened via <see cref="App.OpenWindowAsync{TRoot}"/>.
/// Has its own component tree, theme instance, and navigation stack.
/// </summary>
public sealed class SecondaryWindow
{
    private Win32Window? win32Window;
    private CocoaWindow? cocoaWindow;
    private X11Window? x11Window;
    private WaylandWindow? waylandWindow;
    private readonly AppWindow appWindow;

    internal SecondaryWindow(Win32Window window)
    {
        win32Window = window;
        appWindow = new AppWindow(() => win32Window);

        window.Destroyed = () =>
        {
            win32Window = null;
            OnClosed?.Invoke();
        };
    }

    internal SecondaryWindow(CocoaWindow window)
    {
        cocoaWindow = window;
        appWindow = new AppWindow(() => cocoaWindow);

        window.Destroyed = () =>
        {
            cocoaWindow = null;
            OnClosed?.Invoke();
        };
    }

    internal SecondaryWindow(X11Window window)
    {
        x11Window = window;
        appWindow = new AppWindow(() => x11Window);

        window.Destroyed = () =>
        {
            x11Window = null;
            OnClosed?.Invoke();
        };
    }

    internal SecondaryWindow(WaylandWindow window)
    {
        waylandWindow = window;
        appWindow = new AppWindow(() => waylandWindow);

        window.Destroyed = () =>
        {
            waylandWindow = null;
            OnClosed?.Invoke();
        };
    }

    /// <summary>Event raised when the secondary window is closed.</summary>
    public event Action? OnClosed;

    /// <summary>The underlying window management for this secondary window.</summary>
    public AppWindow Window => appWindow;

    /// <summary>Closes this secondary window.</summary>
    public void Close()
    {
        win32Window?.Close();
        cocoaWindow?.Close();
        x11Window?.Close();
        waylandWindow?.Close();
    }
}

/// <summary>
/// Global hotkey management. Register and unregister hotkeys that fire
/// even when the app does not have focus.
/// </summary>
public sealed class AppHotkeys
{
    private readonly Dictionary<int, GlobalHotkey> registered = [];
    private int nextId = 1;

    /// <summary>
    /// Routes a WM_HOTKEY message to the appropriate registered handler.
    /// </summary>
    internal void HandleHotkeyMessage(int hotkeyId)
    {
        if (registered.TryGetValue(hotkeyId, out GlobalHotkey? hotkey))
        {
            hotkey.OnPress();
        }
    }

    /// <summary>
    /// Registers a global hotkey with a simple press handler.
    /// </summary>
    /// <param name="hotkey">The key combination to register.</param>
    /// <param name="onPress">Handler invoked when the hotkey is pressed.</param>
    /// <exception cref="HotkeyConflictException">
    /// Thrown when the hotkey is already registered by another application.
    /// </exception>
    public void Register(Hotkey hotkey, Action onPress)
    {
        Register(new GlobalHotkey { Hotkey = hotkey, OnPress = onPress });
    }

    /// <summary>
    /// Registers a global hotkey with full configuration.
    /// </summary>
    /// <param name="globalHotkey">The hotkey configuration including label and handler.</param>
    /// <exception cref="HotkeyConflictException">
    /// Thrown when the hotkey is already registered by another application.
    /// </exception>
    public void Register(GlobalHotkey globalHotkey)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Global hotkeys are only supported on Windows.");
        }

        nint hwnd = App.nativeWindow?.Handle
            ?? throw new InvalidOperationException("App is not running. Call App.Run first.");

        foreach (GlobalHotkey existing in registered.Values)
        {
            if (existing.Hotkey == globalHotkey.Hotkey)
            {
                throw new HotkeyConflictException(globalHotkey.Hotkey);
            }
        }

        int id = nextId++;
        uint mods = MapModifiers(globalHotkey.Hotkey.Modifiers);
        uint vk = (uint)Win32Input.MapKeyToVirtualKey(globalHotkey.Hotkey.Key);

        if (!Win32.RegisterHotKey(hwnd, id, mods, vk))
        {
            throw new HotkeyConflictException(
                globalHotkey.Hotkey,
                $"Failed to register hotkey {globalHotkey.Hotkey}: it may already be registered by another application.");
        }

        registered[id] = globalHotkey;
    }

    /// <summary>
    /// Unregisters a previously registered global hotkey.
    /// </summary>
    /// <param name="hotkey">The key combination to unregister.</param>
    public void Unregister(Hotkey hotkey)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Global hotkeys are only supported on Windows.");
        }

        nint hwnd = App.nativeWindow?.Handle
            ?? throw new InvalidOperationException("App is not running. Call App.Run first.");

        int? idToRemove = null;
        foreach (KeyValuePair<int, GlobalHotkey> kvp in registered)
        {
            if (kvp.Value.Hotkey == hotkey)
            {
                idToRemove = kvp.Key;
                break;
            }
        }

        if (idToRemove.HasValue)
        {
            Win32.UnregisterHotKey(hwnd, idToRemove.Value);
            registered.Remove(idToRemove.Value);
        }
    }

    /// <summary>
    /// Returns all currently registered global hotkeys.
    /// </summary>
    public IReadOnlyList<GlobalHotkey> GetRegistered()
    {
        return [.. registered.Values];
    }

    private static uint MapModifiers(ModifierKeys modifiers)
    {
        uint mods = 0;
        if (modifiers.HasFlag(ModifierKeys.Alt)) { mods |= Win32.MOD_ALT; }
        if (modifiers.HasFlag(ModifierKeys.Ctrl)) { mods |= Win32.MOD_CONTROL; }
        if (modifiers.HasFlag(ModifierKeys.Shift)) { mods |= Win32.MOD_SHIFT; }
        if (modifiers.HasFlag(ModifierKeys.Meta)) { mods |= Win32.MOD_WIN; }
        // Holding the combination must not fire it repeatedly.
        return mods | Win32.MOD_NOREPEAT;
    }
}

/// <summary>
/// Application startup configuration passed to <see cref="App.Run{TRoot}"/>.
/// </summary>
public sealed class AppConfig
{
    /// <summary>
    /// The theme that supplies every control's colours, fonts, and metrics. Assign a
    /// built-in theme — <see cref="AppleTheme"/>, <see cref="FluentTheme"/>, or
    /// <see cref="Material3Theme"/> — or your own <see cref="CascadeTheme"/> subclass,
    /// e.g. <c>config.Theme = new AppleTheme(ThemeMode.Dark);</c>. When left null, a
    /// default <see cref="FluentTheme"/> is used.
    /// </summary>
    public CascadeTheme? Theme { get; set; }

    /// <summary>
    /// Whether the UI follows light, dark, or the OS setting. A theme constructed with an
    /// explicit mode (e.g. <c>new AppleTheme(ThemeMode.Dark)</c>) already carries its own
    /// mode; one in <see cref="ThemeMode.System"/> takes this one, and by default follows the OS.
    /// </summary>
    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;

    /// <summary>
    /// When true, only one instance of the application runs at a time. A second
    /// launch forwards its command-line arguments to the already-running instance
    /// (delivered via <see cref="App.OnSecondInstanceLaunched"/>, which also brings
    /// the primary window to the foreground) and then exits without opening a
    /// window. Windows-only for now.
    /// </summary>
    public bool SingleInstance { get; set; }

    /// <summary>Whether to start the window minimized.</summary>
    public bool StartMinimized { get; set; }

    /// <summary>
    /// Whether the window takes activation (keyboard focus, the front) when it first appears.
    /// Default true. Set false for a window that should open behind the app the user is in: a
    /// tool started in the background, or a render or test fixture that must not take focus
    /// from the window someone is working in. Windows only; elsewhere the window manager decides.
    /// </summary>
    public bool ActivateOnStartup { get; set; } = true;

    /// <summary>Initial window size in logical pixels (DIP). Defaults to 1280×720. Automatically scaled by system DPI.</summary>
    public Size? WindowSize { get; set; }

    /// <summary>System tray icon configuration.</summary>
    public TrayIcon? Tray { get; set; }

    /// <summary>
    /// Which GPU renders the app. The default, <see cref="GpuPreference.Auto"/>, lets the operating
    /// system choose (the GPU driving the display, honouring the user's per-app graphics setting).
    /// </summary>
    public GpuPreference Gpu { get; set; } = GpuPreference.Auto;

    /// <summary>
    /// GPU render backend provider. Defaults to Etch in <see cref="App.Run{T}(System.Action{AppConfig})"/>,
    /// so apps render without any explicit setup. <c>config.UseEtch()</c> is optional
    /// (it sets this to the same Etch provider) and kept for back-compat.
    /// </summary>
    internal EtchBackendProvider? BackendProvider { get; set; }
}

/// <summary>Which GPU adapter renders the app (<see cref="AppConfig.Gpu"/>).</summary>
public enum GpuPreference
{
    /// <summary>
    /// The operating system's choice: on Windows the GPU driving the display, adjusted by the user's
    /// per-app graphics setting. Falls back to the software adapter when there is no usable GPU
    /// (virtual machines, some remote sessions).
    /// </summary>
    Auto,

    /// <summary>Prefer the integrated GPU. Keeps a discrete GPU asleep on hybrid laptops.</summary>
    LowPower,

    /// <summary>Prefer the discrete GPU, for content that genuinely needs it.</summary>
    HighPerformance,

    /// <summary>
    /// Render through the platform's software GPU (WARP on Windows): the GPU pipeline, run on the
    /// CPU. No graphics driver is loaded.
    /// </summary>
    Software,

    /// <summary>
    /// No GPU at all: Etch's CPU composer renders only the changed tiles and the window is
    /// presented with GDI. No graphics device, driver or swapchain is created, which makes this
    /// the leanest choice for small, mostly-idle windows such as tray popups (a hidden 820×520
    /// popup holds about 15 MB instead of about 60 MB on a discrete GPU). Frames cost a little
    /// more CPU than on a GPU.
    /// </summary>
    Cpu,
}



/// <summary>
/// Parsed command-line arguments available via <see cref="App.Args"/>.
/// </summary>
public sealed class AppArgs
{
    private string[] raw = [];

    /// <summary>
    /// The raw command-line arguments as provided by the OS.
    /// </summary>
    public IReadOnlyList<string> Raw => raw;

    /// <summary>
    /// Populates the raw arguments. Called by App.Run before the configure callback.
    /// </summary>
    internal void SetRaw(string[] args)
    {
        raw = args;
    }

    /// <summary>
    /// Returns true if the specified flag is present in the arguments.
    /// </summary>
    /// <param name="flag">The flag to check (e.g. "--debug").</param>
    public bool Has(string flag)
    {
        foreach (string arg in raw)
        {
            if (string.Equals(arg, flag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the value following the specified flag, or null if not found.
    /// </summary>
    /// <param name="flag">The flag whose value to retrieve (e.g. "--port").</param>
    public string? Get(string flag)
    {
        for (int i = 0; i < raw.Length - 1; i++)
        {
            if (string.Equals(raw[i], flag, StringComparison.Ordinal))
            {
                return raw[i + 1];
            }
        }

        return null;
    }
}

/// <summary>
/// Taskbar progress indicator state for Windows 11. No-op on other platforms.
/// </summary>
public sealed class TaskbarProgress
{
    /// <summary>
    /// An indeterminate progress indicator (pulsing animation).
    /// </summary>
    public static TaskbarProgress Indeterminate { get; } = new() { State = TaskbarProgressState.Indeterminate };

    /// <summary>
    /// No progress indicator (clears any existing indicator).
    /// </summary>
    public static TaskbarProgress None { get; } = new() { State = TaskbarProgressState.None };

    /// <summary>The progress indicator state.</summary>
    public TaskbarProgressState State { get; init; } = TaskbarProgressState.None;

    /// <summary>The progress value (0.0–1.0). Only used when State is Normal.</summary>
    public float Value { get; init; }
}

/// <summary>
/// The visual state of the taskbar progress indicator.
/// </summary>
public enum TaskbarProgressState
{
    /// <summary>No progress indicator shown.</summary>
    None,

    /// <summary>Normal progress bar (green).</summary>
    Normal,

    /// <summary>Paused progress bar (yellow).</summary>
    Paused,

    /// <summary>Error progress bar (red).</summary>
    Error,

    /// <summary>Indeterminate pulsing animation.</summary>
    Indeterminate
}

/// <summary>
/// The result of a close request, returned by component OnCloseRequested handlers.
/// </summary>
public enum CloseResult
{
    /// <summary>
    /// The close request has been handled by the application. The window
    /// will not close — the application will handle it asynchronously.
    /// </summary>
    Handled,

    /// <summary>
    /// Allow the close to proceed normally.
    /// </summary>
    Propagate
}
