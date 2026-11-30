using System.IO;
using System.Reflection;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.ToolBridgeCommands))]

namespace BricsCadUnifiedMenu;

/// <summary>
/// BricsCAD only registers commands that belong to the assembly passed directly to NETLOAD.
/// These bridge commands keep the original HAG and CoPre360 binaries unchanged and invoke
/// their existing public command methods through reflection.
/// </summary>
public sealed class ToolBridgeCommands
{
    private static readonly object Gate = new();
    private static bool _resolverInstalled;
    private static object? _hagCommands;
    private static Type? _hagCommandsType;
    private static object? _hagClassifyCommands;
    private static Type? _hagClassifyCommandsType;
    private static object? _coPreCommands;
    private static Type? _coPreCommandsType;
    private static bool _coPreInitialized;
    private static bool _coPreErrorReported;

    [CommandMethod("HAGTOOLS")]
    public void HagTools() => InvokeHag("ShowTools");

    [CommandMethod("HAGABOUT")]
    public void HagAbout() => InvokeHag("About");

    [CommandMethod("HAGCLASSIFY")]
    public void HagClassify() => InvokeHagClassify("Classify");

    [CommandMethod("COPRE360")]
    public void CoPre360() => InvokeCoPre("ImportCoPre360");

    [CommandMethod("COPRE360OPEN")]
    public void CoPre360Open() => InvokeCoPre("OpenNearestPanorama");

    [CommandMethod("COPRE360ZOOM")]
    public void CoPre360Zoom() => InvokeCoPre("ZoomCameras");

    [CommandMethod("COPRE360CLEAR")]
    public void CoPre360Clear() => InvokeCoPre("ClearProjects");

    [CommandMethod("COPRE360VPON")]
    public void CoPre360ViewportOn() => InvokeCoPre("ViewportOn");

    [CommandMethod("COPRE360VPOFF")]
    public void CoPre360ViewportOff() => InvokeCoPre("ViewportOff");

    [CommandMethod("COPRE360SHOW")]
    public void CoPre360Show() => InvokeCoPre("ShowOverlay");

    [CommandMethod("COPRE360HIDE")]
    public void CoPre360Hide() => InvokeCoPre("HideOverlay");

    [CommandMethod("COPRE360REFRESH")]
    public void CoPre360Refresh() => InvokeCoPre("RefreshOverlay");

    [CommandMethod("COPRE360RIBBON")]
    public void CoPre360Ribbon() => InvokeCoPre("RestoreRibbon");

    [CommandMethod("COPRE360PALETTE")]
    public void CoPre360Palette() => InvokeCoPre("ShowPalette");

    [CommandMethod("COPRE360PALETTECLOSE")]
    public void CoPre360PaletteClose() => InvokeCoPre("HidePalette");

    [CommandMethod("COPRE360ABOUT")]
    public void CoPre360About() => InvokeCoPre("About");

    internal static void EnsureCoPreInitialized()
    {
        lock (Gate)
        {
            if (_coPreInitialized) return;
            try
            {
                EnsureCoPreLoaded();
                InvokeMethod(_coPreCommandsType!, _coPreCommands, "Initialize");
                _coPreInitialized = true;
            }
            catch (System.Exception ex)
            {
                if (_coPreErrorReported) return;
                _coPreErrorReported = true;
                Report("CoPre360 başlatılamadı", ex);
            }
        }
    }

    internal static bool IsCoPrePaletteVisible()
    {
        try
        {
            EnsureCoPreInitialized();
            var manager = LoadCompanionAssembly("BricsCadCoPre360.dll", "BricsCadCoPre360")
                .GetType("BricsCadCoPre360.PaletteManager", true);
            var field = manager!.GetField("_palette", BindingFlags.Static | BindingFlags.NonPublic);
            object? palette = field?.GetValue(null);
            var property = palette?.GetType().GetProperty("Visible", BindingFlags.Instance | BindingFlags.Public);
            return property?.GetValue(palette) is bool visible && visible;
        }
        catch
        {
            return false;
        }
    }

    private static void InvokeHag(string methodName)
    {
        try
        {
            lock (Gate)
            {
                if (_hagCommandsType == null)
                {
                    var assembly = LoadCompanionAssembly("BricsCadHagV0461PureLas.dll", "BricsCadHagV0461PureLas");
                    _hagCommandsType = assembly.GetType("BricsCadHag.Commands", true);
                    _hagCommands = Activator.CreateInstance(_hagCommandsType!);
                }
            }
            InvokeMethod(_hagCommandsType!, _hagCommands, methodName);
        }
        catch (System.Exception ex)
        {
            Report($"HAG {methodName} çalıştırılamadı", ex);
        }
    }

    private static void InvokeHagClassify(string methodName)
    {
        try
        {
            lock (Gate)
            {
                if (_hagClassifyCommandsType == null)
                {
                    var assembly = LoadCompanionAssembly("BricsCadHagV0461PureLas.dll", "BricsCadHagV0461PureLas");
                    _hagClassifyCommandsType = assembly.GetType("BricsCadHag.ClassifyCommands", true);
                    _hagClassifyCommands = Activator.CreateInstance(_hagClassifyCommandsType!);
                }
            }
            InvokeMethod(_hagClassifyCommandsType!, _hagClassifyCommands, methodName);
        }
        catch (System.Exception ex)
        {
            Report($"HAG {methodName} çalıştırılamadı", ex);
        }
    }

    private static void InvokeCoPre(string methodName)
    {
        try
        {
            EnsureCoPreInitialized();
            InvokeMethod(_coPreCommandsType!, _coPreCommands, methodName);
        }
        catch (System.Exception ex)
        {
            Report($"CoPre360 {methodName} çalıştırılamadı", ex);
        }
    }

    private static void EnsureCoPreLoaded()
    {
        if (_coPreCommandsType != null) return;
        var assembly = LoadCompanionAssembly("BricsCadCoPre360.dll", "BricsCadCoPre360");
        _coPreCommandsType = assembly.GetType("BricsCadCoPre360.Commands", true);
        _coPreCommands = Activator.CreateInstance(_coPreCommandsType!);
    }

    private static Assembly LoadCompanionAssembly(string fileName, string assemblyName)
    {
        InstallResolver();

        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
            string.Equals(a.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase));
        if (loaded != null) return loaded;

        string folder = Path.GetDirectoryName(typeof(ToolBridgeCommands).Assembly.Location)
            ?? throw new InvalidOperationException("Birleşik menü klasörü belirlenemedi.");
        string path = Path.Combine(folder, fileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Gerekli dosya aynı klasörde bulunamadı: {fileName}", path);

        return Assembly.LoadFrom(path);
    }

    private static void InstallResolver()
    {
        if (_resolverInstalled) return;
        lock (Gate)
        {
            if (_resolverInstalled) return;
            AppDomain.CurrentDomain.AssemblyResolve += ResolveFromMenuFolder;
            _resolverInstalled = true;
        }
    }

    private static Assembly? ResolveFromMenuFolder(object? sender, ResolveEventArgs args)
    {
        try
        {
            string? simpleName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(simpleName)) return null;
            string? folder = Path.GetDirectoryName(typeof(ToolBridgeCommands).Assembly.Location);
            if (string.IsNullOrWhiteSpace(folder)) return null;
            string candidate = Path.Combine(folder, simpleName + ".dll");
            return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        }
        catch
        {
            return null;
        }
    }

    private static void InvokeMethod(Type type, object? instance, string methodName)
    {
        var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            ?? throw new MissingMethodException(type.FullName, methodName);
        method.Invoke(method.IsStatic ? null : instance, null);
    }

    private static void Report(string title, System.Exception exception)
    {
        System.Exception actual = exception is TargetInvocationException { InnerException: not null }
            ? exception.InnerException
            : exception;
        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            $"\nHAG & CoPre360 - {title}: {actual.Message}");
    }
}
