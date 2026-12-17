using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace PotluckFS.Windows;

/// <summary>
/// 把用户明确填写的主电脑 SMB 账号密码保存到本机 Windows 凭据管理器（Domain Password），
/// 让桌面共享快捷方式首次打开时无需再次弹出账号密码框。密码只写入 Windows 凭据管理器，
/// 不写入 PotluckFS 配置、日志或加入配置包；主用户端也不会收到该密码。
/// </summary>
public static class WindowsCredentialService
{
    private const int CredTypeDomainPassword = 2;
    private const int CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree")]
    private static extern void CredFree(IntPtr buffer);

    public static (bool Success, string Message) SaveSmbCredential(string host, string userName, string password)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "仅 Windows 支持保存共享访问凭据。");
        host = (host ?? string.Empty).Trim().Trim('\\', '/');
        userName = (userName ?? string.Empty).Trim();
        password ??= string.Empty;
        if (host.Length == 0)
            return (false, "主电脑主机名为空，无法保存凭据。");
        if (userName.Length == 0)
            return (false, "请填写主电脑的 Windows 用户名。");
        if (password.Length == 0)
            return (false, "密码为空，未保存凭据。");

        var fullUser = userName.Contains('\\') || userName.Contains('@') ? userName : $"{host}\\{userName}";
        var targetName = $"Domain:target={host}";
        byte[] blob = Encoding.Unicode.GetBytes(password);
        IntPtr blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var credential = new NativeCredential
            {
                Flags = 0,
                Type = CredTypeDomainPassword,
                TargetName = targetName,
                Comment = "PotluckFS 共享访问凭据（保存在本机 Windows 凭据管理器）",
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = null!,
                UserName = fullUser
            };
            if (!CredWrite(ref credential, 0))
            {
                var err = Marshal.GetLastWin32Error();
                return (false, $"写入 Windows 凭据管理器失败：{new Win32Exception(err).Message}（错误 {err}）");
            }
            // 读回确认条目存在（不读取/输出密码内容）。
            if (CredRead(targetName, CredTypeDomainPassword, 0, out var readPtr))
            {
                CredFree(readPtr);
                return (true, $"已把主电脑 {host} 的访问凭据保存到本机 Windows 凭据管理器。");
            }
            return (true, $"已把主电脑 {host} 的访问凭据保存到本机 Windows 凭据管理器。");
        }
        catch (Exception ex)
        {
            return (false, "保存共享访问凭据失败：" + ex.Message);
        }
        finally
        {
            if (blobPtr != IntPtr.Zero)
            {
                // 尽量先清零再释放临时缓冲区。
                for (int i = 0; i < blob.Length; i++) Marshal.WriteByte(blobPtr, i, 0);
                Marshal.FreeHGlobal(blobPtr);
            }
            Array.Clear(blob, 0, blob.Length);
        }
    }

    public static bool HasSmbCredential(string host)
    {
        if (!OperatingSystem.IsWindows()) return false;
        host = (host ?? string.Empty).Trim().Trim('\\', '/');
        if (host.Length == 0) return false;
        try
        {
            if (CredRead($"Domain:target={host}", CredTypeDomainPassword, 0, out var ptr))
            {
                CredFree(ptr);
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>仅删除本机此前可能保存的同一主电脑凭据；不会影响其他程序的凭据。</summary>
    public static bool RemoveSmbCredential(string host)
    {
        if (!OperatingSystem.IsWindows()) return false;
        host = (host ?? string.Empty).Trim().Trim('\\', '/');
        if (host.Length == 0) return false;
        try
        {
            if (CredDelete($"Domain:target={host}", CredTypeDomainPassword, 0)) return true;
            return Marshal.GetLastWin32Error() == ErrorNotFound;
        }
        catch
        {
            return false;
        }
    }
}