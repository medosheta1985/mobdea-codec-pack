using System.Runtime.InteropServices;
using System.Text;

namespace Mobdea.Core.Playback;

/// <summary>
/// Minimal, audited libmpv client API surface. Delegates are resolved explicitly
/// so a missing or incompatible libmpv-2.dll produces a managed error instead of
/// a process-wide DLL load failure.
/// </summary>
internal sealed class MpvNative : IDisposable
{
    internal const int EventNone = 0;
    internal const int EventShutdown = 1;
    internal const int EventLogMessage = 2;
    internal const int EventGetPropertyReply = 3;
    internal const int EventSetPropertyReply = 4;
    internal const int EventCommandReply = 5;
    internal const int EventStartFile = 6;
    internal const int EventEndFile = 7;
    internal const int EventFileLoaded = 8;
    internal const int EventSeek = 20;
    internal const int EventPlaybackRestart = 21;
    internal const int EventPropertyChange = 22;
    internal const int EventQueueOverflow = 24;

    internal const int FormatNone = 0;
    internal const int FormatString = 1;
    internal const int FormatOsdString = 2;
    internal const int FormatFlag = 3;
    internal const int FormatInt64 = 4;
    internal const int FormatDouble = 5;

    private const string LibraryName = "libmpv-2.dll";

    private readonly IntPtr _module;
    private readonly MpvCreate _create;
    private readonly MpvInitialize _initialize;
    private readonly MpvSetOptionString _setOptionString;
    private readonly MpvSetPropertyString _setPropertyString;
    private readonly MpvGetPropertyString _getPropertyString;
    private readonly MpvObserveProperty _observeProperty;
    private readonly MpvCommand _command;
    private readonly MpvWaitEvent _waitEvent;
    private readonly MpvTerminateDestroy _terminateDestroy;
    private readonly MpvFree _free;
    private readonly MpvErrorString _errorString;
    private readonly MpvRequestLogMessages _requestLogMessages;

    private bool _disposed;

    private MpvNative(string path)
    {
        _module = NativeLibrary.Load(path);
        _create = Get<MpvCreate>("mpv_create");
        _initialize = Get<MpvInitialize>("mpv_initialize");
        _setOptionString = Get<MpvSetOptionString>("mpv_set_option_string");
        _setPropertyString = Get<MpvSetPropertyString>("mpv_set_property_string");
        _getPropertyString = Get<MpvGetPropertyString>("mpv_get_property_string");
        _observeProperty = Get<MpvObserveProperty>("mpv_observe_property");
        _command = Get<MpvCommand>("mpv_command");
        _waitEvent = Get<MpvWaitEvent>("mpv_wait_event");
        _terminateDestroy = Get<MpvTerminateDestroy>("mpv_terminate_destroy");
        _free = Get<MpvFree>("mpv_free");
        _errorString = Get<MpvErrorString>("mpv_error_string");
        _requestLogMessages = Get<MpvRequestLogMessages>("mpv_request_log_messages");
    }

    public static bool TryLoad(string path, out MpvNative? native, out string? error)
    {
        native = null;
        error = null;
        if (!File.Exists(path))
        {
            error = $"libmpv engine was not found at {path}. Install the Player Engine component.";
            return false;
        }

        try
        {
            native = new MpvNative(path);
            return true;
        }
        catch (Exception ex)
        {
            error = $"libmpv could not be loaded: {ex.Message}. The file may be the wrong architecture or incomplete.";
            return false;
        }
    }

    public IntPtr Create() => _create();

    public int Initialize(IntPtr context) => _initialize(context);

    public int SetOptionString(IntPtr context, string name, string value) =>
        _setOptionString(context, name, value);

    public int SetPropertyString(IntPtr context, string name, string value) =>
        _setPropertyString(context, name, value);

    public string? GetPropertyString(IntPtr context, string name)
    {
        var pointer = _getPropertyString(context, name);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUTF8(pointer);
        }
        finally
        {
            _free(pointer);
        }
    }

    public int ObserveProperty(IntPtr context, ulong replyUserData, string name, int format) =>
        _observeProperty(context, replyUserData, name, format);

    public int Command(IntPtr context, params string[] arguments)
    {
        var pointers = new IntPtr[arguments.Length + 1];
        var block = IntPtr.Zero;
        try
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                pointers[i] = AllocUtf8(arguments[i]);
            }
            pointers[^1] = IntPtr.Zero;

            block = Marshal.AllocHGlobal(IntPtr.Size * pointers.Length);
            Marshal.Copy(pointers, 0, block, pointers.Length);
            return _command(context, block);
        }
        finally
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                if (pointers[i] != IntPtr.Zero) Marshal.FreeHGlobal(pointers[i]);
            }
            if (block != IntPtr.Zero) Marshal.FreeHGlobal(block);
        }
    }

    public MpvEvent WaitEvent(IntPtr context, double timeoutSeconds)
    {
        var pointer = _waitEvent(context, timeoutSeconds);
        return pointer == IntPtr.Zero ? default : Marshal.PtrToStructure<MpvEvent>(pointer);
    }

    public void TerminateDestroy(IntPtr context) => _terminateDestroy(context);

    public string ErrorString(int code)
    {
        var pointer = _errorString(code);
        return pointer == IntPtr.Zero ? $"mpv error {code}" : Marshal.PtrToStringUTF8(pointer) ?? $"mpv error {code}";
    }

    public void RequestLogMessages(IntPtr context, string level) =>
        _requestLogMessages(context, level);

    public static MpvEventProperty ReadProperty(IntPtr data) =>
        data == IntPtr.Zero ? default : Marshal.PtrToStructure<MpvEventProperty>(data);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            NativeLibrary.Free(_module);
        }
        catch { }
    }

    private T Get<T>(string export) where T : Delegate
    {
        var pointer = NativeLibrary.GetExport(_module, export);
        return Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    private static IntPtr AllocUtf8(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + "\0");
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEvent
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserData;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEventEndFile
    {
        public int Reason;
        public int Error;
        public ulong PlaylistEntryId;
        public int PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MpvEventLogMessage
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
        public int LogLevel;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvCreate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvInitialize(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvSetOptionString(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvSetPropertyString(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvGetPropertyString(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvObserveProperty(IntPtr context, ulong replyUserData,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvCommand(IntPtr context, IntPtr arguments);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvWaitEvent(IntPtr context, double timeoutSeconds);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvTerminateDestroy(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvFree(IntPtr pointer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvErrorString(int error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvRequestLogMessages(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string level);
}
