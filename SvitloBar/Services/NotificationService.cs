using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using SvitloBar.Core.Models;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Drawing = System.Drawing;

namespace SvitloBar.Services;

/// <summary>
/// Delivers native Windows 11 Toast notifications for unpackaged Single-File <c>SvitloBar.exe</c>
/// by registering an explicit AUMID (<c>SvitloBar.App</c>), HKCU AUMID metadata, a Start Menu shortcut,
/// and an extracted PNG application logo on disk.
/// </summary>
public sealed class NotificationService : INotificationService
{
    /// <summary>
    /// Explicit Application User Model ID registered for SvitloBar Toast notifications.
    /// </summary>
    public const string AppUserModelId = "SvitloBar.App";

    private const string AppDisplayName = "SvitloBar";
    private const string AumidRegistrySubKey = @"Software\Classes\AppUserModelId\" + AppUserModelId;
    private static readonly Uri EmbeddedIconUri =
        new("pack://application:,,,/Resources/Icons/SvitloBar.ico", UriKind.Absolute);

    private readonly AppDataPaths _paths;
    private readonly object _syncRoot = new();

    private bool _initialized;
    private string? _logoFilePath;

    /// <inheritdoc />
    public event EventHandler? NotificationActivated;

    /// <summary>
    /// Initializes a new <see cref="NotificationService"/>.
    /// </summary>
    /// <param name="paths">Application data paths where the extracted Toast logo PNG is cached.</param>
    public NotificationService(AppDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
    }

    /// <inheritdoc />
    public void Initialize()
    {
        lock (_syncRoot)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
        }

        try
        {
            _ = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        }
        catch
        {
            // Continue safely if the OS rejects explicit AUMID assignment.
        }

        _logoFilePath = EnsureToastLogoExtracted();
        TryRegisterAumidInRegistry(_logoFilePath);
        TryEnsureStartMenuShortcut();
    }

    /// <inheritdoc />
    public bool ShowNotification(string title, string body, bool silent = true)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        Initialize();

        try
        {
            string xml = BuildToastXml(title, body, _logoFilePath, silent);
            var document = new XmlDocument();
            document.LoadXml(xml);

            var toast = new ToastNotification(document);
            toast.Activated += (_, _) => NotificationActivated?.Invoke(this, EventArgs.Empty);

            var notifier = ToastNotificationManager.CreateToastNotifier(AppUserModelId);
            if (notifier.Setting != NotificationSetting.Enabled)
            {
                return false;
            }

            notifier.Show(toast);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Toast rejected: {0}", ex);
            return false;
        }
    }

    /// <summary>
    /// Builds escaped Windows Toast Generic XML with optional on-disk app logo override and silent audio flag.
    /// </summary>
    internal static string BuildToastXml(string title, string body, string? logoFilePath, bool silent)
    {
        string escapedTitle = SecurityElement.Escape(title?.Trim() ?? string.Empty) ?? string.Empty;
        string escapedBody = SecurityElement.Escape(body?.Trim() ?? string.Empty) ?? string.Empty;

        var sb = new StringBuilder(512);
        sb.Append("<toast><visual><binding template=\"ToastGeneric\">");
        sb.Append("<text>").Append(escapedTitle).Append("</text>");
        if (!string.IsNullOrEmpty(escapedBody))
        {
            sb.Append("<text>").Append(escapedBody).Append("</text>");
        }

        if (!string.IsNullOrWhiteSpace(logoFilePath) && File.Exists(logoFilePath))
        {
            string fileUri = new Uri(logoFilePath, UriKind.Absolute).AbsoluteUri;
            string escapedUri = SecurityElement.Escape(fileUri) ?? fileUri;
            sb.Append("<image placement=\"appLogoOverride\" hint-crop=\"none\" src=\"")
              .Append(escapedUri)
              .Append("\" />");
        }

        sb.Append("</binding></visual>");
        if (silent)
        {
            sb.Append("<audio silent=\"true\" />");
        }

        sb.Append("</toast>");
        return sb.ToString();
    }

    private string? EnsureToastLogoExtracted()
    {
        try
        {
            string targetPath = _paths.ToastLogoFilePath;
            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
            {
                return targetPath;
            }

            _paths.EnsureDirectoryExists();

            if (TryExtractIconResourceAsPng(targetPath))
            {
                return targetPath;
            }

            // Fallback: render crisp vector lightning badge from TrayIconRenderer.
            using var fallbackBitmap = TrayIconRenderer.RenderBitmap(PowerStatus.PowerOn, isOffline: false, size: 64);
            fallbackBitmap.Save(targetPath, ImageFormat.Png);
            return targetPath;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryExtractIconResourceAsPng(string targetPath)
    {
        try
        {
            if (Application.Current is null)
            {
                return false;
            }

            var resourceInfo = Application.GetResourceStream(EmbeddedIconUri);
            if (resourceInfo?.Stream is null)
            {
                return false;
            }

            using var stream = resourceInfo.Stream;
            using var icon = new Drawing.Icon(stream, new Drawing.Size(64, 64));
            using var bitmap = icon.ToBitmap();
            bitmap.Save(targetPath, ImageFormat.Png);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryRegisterAumidInRegistry(string? logoFilePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AumidRegistrySubKey, writable: true);
            if (key is null)
            {
                return;
            }

            key.SetValue("DisplayName", AppDisplayName, RegistryValueKind.String);
            key.SetValue("IconBackgroundColor", "0", RegistryValueKind.String);

            if (!string.IsNullOrWhiteSpace(logoFilePath) && File.Exists(logoFilePath))
            {
                key.SetValue("IconUri", logoFilePath, RegistryValueKind.String);
            }
        }
        catch
        {
            // Non-fatal if Registry write is restricted by system policy.
        }
    }

    private static void TryEnsureStartMenuShortcut()
    {
        try
        {
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath) ||
                !File.Exists(processPath) ||
                Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string programsDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (string.IsNullOrWhiteSpace(programsDir))
            {
                return;
            }

            Directory.CreateDirectory(programsDir);
            string shortcutPath = Path.Combine(programsDir, $"{AppDisplayName}.lnk");

            var shellLink = (IShellLinkW)(object)new ShellLinkCoClass();
            try
            {
                shellLink.SetPath(processPath);
                shellLink.SetWorkingDirectory(Path.GetDirectoryName(processPath) ?? string.Empty);
                shellLink.SetIconLocation(processPath, 0);

                var propertyStore = (IPropertyStore)shellLink;
                var appIdKey = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5); // System.AppUserModel.ID
                var variant = PropVariant.FromString(AppUserModelId);
                try
                {
                    Marshal.ThrowExceptionForHR(propertyStore.SetValue(ref appIdKey, ref variant));
                    Marshal.ThrowExceptionForHR(propertyStore.Commit());
                }
                finally
                {
                    variant.Dispose();
                }

                var persistFile = (IPersistFile)shellLink;
                persistFile.Save(shortcutPath, fRemember: true);
            }
            finally
            {
                _ = Marshal.ReleaseComObject(shellLink);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Shortcut registration failed: {0}", ex.Message);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    [DllImport("ole32.dll", PreserveSig = true)]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class ShellLinkCoClass
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotKey(out ushort pwHotkey);
        void SetHotKey(ushort wHotKey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint propertyCount);
        [PreserveSig] int GetAt(uint propertyIndex, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    // The union must also fit a counted array (count and aligned pointer).
    [StructLayout(LayoutKind.Sequential)]
    private struct CountedArray
    {
        public uint Count;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct PropVariant : IDisposable
    {
        [FieldOffset(0)]
        public ushort Vt;

        [FieldOffset(8)]
        public IntPtr PointerValue;

        [FieldOffset(8)]
        private CountedArray _array;

        public static PropVariant FromString(string value) => new()
        {
            Vt = 31, // VT_LPWSTR
            PointerValue = Marshal.StringToCoTaskMemUni(value)
        };

        public void Dispose()
        {
            if (PointerValue != IntPtr.Zero)
            {
                _ = PropVariantClear(ref this);
            }
        }
    }
}
