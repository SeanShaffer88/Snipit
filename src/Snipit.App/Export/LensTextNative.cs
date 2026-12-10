using System.IO;
using System.Runtime.InteropServices;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// The LensText ABI (lenstext.h, version 1.x), bound at run time. No
/// LensText file is linked into Snipit. The DLL is loaded only when the
/// user picks the LensText engine. A missing or bad DLL is a failed read,
/// never a failed start of Snipit.
/// </summary>
internal static class LensTextNative
{
    // LenstextStatus values from lenstext.h.
    public const int StatusOk = 0;
    public const int StatusModelMissing = 5;

    /// <summary>LenstextConfig. The field order and sizes match the C struct.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Config
    {
        public uint StructSize;
        public IntPtr Language;
        public IntPtr ModelDir;
        public int EnablePreprocessing;
        public int ThreadCount;
        public uint Flags;
    }

    /// <summary>Ask the engine for word boxes, not only lines (LENSTEXT_FLAG_INCLUDE_WORDS).</summary>
    public const uint FlagIncludeWords = 0x00000001u;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int CreateDelegate(ref Config config, out IntPtr engine);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void DestroyDelegate(IntPtr engine);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int OcrRgbaDelegate(IntPtr engine, byte[] pixels, uint width, uint height, uint strideBytes, out IntPtr json);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void FreeStringDelegate(IntPtr text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr LastErrorDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr VersionDelegate();

    /// <summary>One loaded DLL: the module handle and the seven bound functions Snipit uses.</summary>
    public sealed class Api
    {
        public required IntPtr Module { get; init; }
        public required CreateDelegate Create { get; init; }
        public required DestroyDelegate Destroy { get; init; }
        public required OcrRgbaDelegate OcrRgba { get; init; }
        public required FreeStringDelegate FreeString { get; init; }
        public required LastErrorDelegate LastError { get; init; }
        public required VersionDelegate Version { get; init; }

        /// <summary>The last error text from the DLL, or an empty string.</summary>
        public string LastErrorText()
        {
            try
            {
                IntPtr p = LastError();
                return p == IntPtr.Zero ? "" : (Marshal.PtrToStringUTF8(p) ?? "");
            }
            catch (Exception) { return ""; }
        }
    }

    /// <summary>
    /// Loads one DLL path and binds the exports. Returns null with a reason
    /// when the file cannot load or an export is absent.
    /// </summary>
    public static Api? TryLoad(string dllPath, out string? error)
    {
        error = null;
        IntPtr module;
        try { module = NativeLibrary.Load(dllPath); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or IOException)
        {
            error = "LensText could not load: " + ex.Message;
            return null;
        }

        try
        {
            return new Api
            {
                Module = module,
                Create = Bind<CreateDelegate>(module, "lenstext_create"),
                Destroy = Bind<DestroyDelegate>(module, "lenstext_destroy"),
                OcrRgba = Bind<OcrRgbaDelegate>(module, "lenstext_ocr_rgba"),
                FreeString = Bind<FreeStringDelegate>(module, "lenstext_free_string"),
                LastError = Bind<LastErrorDelegate>(module, "lenstext_last_error"),
                Version = Bind<VersionDelegate>(module, "lenstext_version"),
            };
        }
        catch (EntryPointNotFoundException ex)
        {
            error = "LensText could not load: " + ex.Message;
            NativeLibrary.Free(module);
            return null;
        }
    }

    /// <summary>Destroys the engine first, then frees the DLL. The order is part of the ABI contract.</summary>
    public static void Unload(Api? api, IntPtr engine)
    {
        if (api is null) return;
        try { if (engine != IntPtr.Zero) api.Destroy(engine); }
        catch (Exception) { /* A bad DLL must not block exit. */ }
        NativeLibrary.Free(api.Module);
    }

    private static T Bind<T>(IntPtr module, string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, export));
}

/// <summary>
/// The one LensText engine for the process. It is created on the first
/// LensText read and kept (the ABI guide: a create per capture reloads the
/// model each time). All native calls run under one lock: one engine, one
/// thread at a time. Every failure is an <see cref="OcrAttempt"/> failure
/// with a reason, so the router can fall back to Windows OCR.
/// </summary>
internal static class LensTextEngineHost
{
    private static readonly object Gate = new();
    private static LensTextNative.Api? _api;
    private static IntPtr _engine;
    private static string? _engineKey;   // dll path + model dir the live engine was built from

    /// <summary>Releases the engine and the DLL (called on exit).</summary>
    public static void Release()
    {
        lock (Gate)
        {
            LensTextNative.Unload(_api, _engine);
            _api = null;
            _engine = IntPtr.Zero;
            _engineKey = null;
        }
    }

    /// <summary>
    /// Reads one RGBA frame. <paramref name="userFolder"/> is the folder the
    /// user set in Settings (may be empty). The DLL search order and the
    /// model rule live in Core (<see cref="LensTextPaths"/>).
    /// </summary>
    public static OcrAttempt RecognizeRgba(byte[] rgba, int width, int height, string? userFolder)
    {
        if (rgba is null || width < 1 || height < 1 || rgba.Length < (long)width * height * 4)
            return OcrAttempt.Fail("LensText got a bad image.");

        lock (Gate)
        {
            var (api, engine, error) = EnsureEngine(userFolder);
            if (api is null || engine == IntPtr.Zero)
                return OcrAttempt.Fail(error ?? "LensText did not start.");

            int status;
            IntPtr jsonPtr;
            try { status = api.OcrRgba(engine, rgba, (uint)width, (uint)height, (uint)(width * 4), out jsonPtr); }
            catch (Exception ex) { return OcrAttempt.Fail("LensText failed: " + ex.Message); }

            if (status != LensTextNative.StatusOk || jsonPtr == IntPtr.Zero)
            {
                string detail = api.LastErrorText();
                return OcrAttempt.Fail(status == LensTextNative.StatusModelMissing
                    ? "LensText language data is not installed."
                    : "LensText failed." + (detail.Length > 0 ? " " + detail : ""));
            }

            try
            {
                string json = Marshal.PtrToStringUTF8(jsonPtr) ?? "";
                return LensTextJson.TryParse(json, width, height, out var words, out string? parseError)
                    ? OcrAttempt.Ok(words)
                    : OcrAttempt.Fail(parseError ?? "LensText gave a bad result.");
            }
            finally { api.FreeString(jsonPtr); }
        }
    }

    private static (LensTextNative.Api? Api, IntPtr Engine, string? Error) EnsureEngine(string? userFolder)
    {
        string programFolder = AppContext.BaseDirectory;
        var candidates = LensTextPaths.DllCandidates(programFolder, userFolder);
        string? dll = LensTextPaths.ResolveDll(candidates, File.Exists);
        if (dll is null)
            return (null, IntPtr.Zero, "LensText is not installed. The file lenstext.dll was not found.");

        string modelDir = LensTextPaths.ModelDirFor(dll);
        string key = dll + "|" + modelDir;
        if (_api is not null && _engine != IntPtr.Zero && _engineKey == key)
            return (_api, _engine, null);

        // The pick changed (new folder in Settings): drop the old engine first.
        ReleaseLocked();

        if (!LensTextPaths.ModelPresent(modelDir, Directory.Exists, p => Directory.GetFiles(p)))
            return (null, IntPtr.Zero, "LensText language data is not installed. The folder " + modelDir + " holds no language file.");

        var api = LensTextNative.TryLoad(dll, out string? loadError);
        if (api is null) return (null, IntPtr.Zero, loadError);

        IntPtr language = Marshal.StringToCoTaskMemUTF8("eng");
        IntPtr model = Marshal.StringToCoTaskMemUTF8(modelDir);
        try
        {
            var config = new LensTextNative.Config
            {
                StructSize = (uint)Marshal.SizeOf<LensTextNative.Config>(),
                Language = language,
                ModelDir = model,
                EnablePreprocessing = 1,
                ThreadCount = 0,
                Flags = LensTextNative.FlagIncludeWords,
            };
            int status = api.Create(ref config, out IntPtr engine);
            if (status != LensTextNative.StatusOk || engine == IntPtr.Zero)
            {
                string detail = api.LastErrorText();
                LensTextNative.Unload(api, IntPtr.Zero);
                return (null, IntPtr.Zero, status == LensTextNative.StatusModelMissing
                    ? "LensText language data is not installed."
                    : "LensText did not start." + (detail.Length > 0 ? " " + detail : ""));
            }
            _api = api;
            _engine = engine;
            _engineKey = key;
            return (api, engine, null);
        }
        catch (Exception ex)
        {
            LensTextNative.Unload(api, IntPtr.Zero);
            return (null, IntPtr.Zero, "LensText did not start: " + ex.Message);
        }
        finally
        {
            Marshal.FreeCoTaskMem(language);
            Marshal.FreeCoTaskMem(model);
        }
    }

    private static void ReleaseLocked()
    {
        LensTextNative.Unload(_api, _engine);
        _api = null;
        _engine = IntPtr.Zero;
        _engineKey = null;
    }
}
