using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using DesktopWidgets.Core;

namespace DesktopWidgets.Services
{
    internal static class Credentials
    {
        private const uint Generic = 1, LocalMachine = 2;
        private const int NotFound = 1168;
        internal const string Prefix = "DesktopWidgets/v1/";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias, UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWrite(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr credentials);
        [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr buffer);

        internal static string Target(string scope, string key)
        {
            Validation.CheckKey(key);
            return Prefix + scope + "/" + key;
        }

        internal static void Write(string target, string secret)
        {
            if (string.IsNullOrEmpty(secret) || secret.Length > 1280 || secret.IndexOf('\0') >= 0)
                throw new ArgumentException("認証情報は 1〜1280 文字で指定してください。", nameof(secret));
            var value = new Credential
            {
                TargetName = target, Type = Generic, Persist = LocalMachine, UserName = "DesktopWidgets",
                CredentialBlobSize = (uint)secret.Length * 2,
                CredentialBlob = Marshal.StringToCoTaskMemUni(secret)
            };
            try
            {
                if (!CredWrite(ref value, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(value.CredentialBlob); }
        }

        internal static string Read(string target)
        {
            if (!CredRead(target, Generic, 0, out var pointer))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == NotFound) return null;
                throw new Win32Exception(error);
            }
            try
            {
                var data = Marshal.PtrToStructure<Credential>(pointer);
                return Marshal.PtrToStringUni(data.CredentialBlob, checked((int)data.CredentialBlobSize / 2));
            }
            finally { CredFree(pointer); }
        }

        internal static IReadOnlyList<string> ListTargets()
        {
            var targets = new List<string>();
            if (!CredEnumerate(Prefix + "*", 0, out uint count, out var list))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == NotFound) return targets;
                throw new Win32Exception(error);
            }
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var value = Marshal.PtrToStructure<Credential>(Marshal.ReadIntPtr(list, i * IntPtr.Size));
                    if (value.Type == Generic && value.TargetName.StartsWith(Prefix, StringComparison.Ordinal))
                        targets.Add(value.TargetName);
                }
                return targets;
            }
            finally { CredFree(list); }
        }

        internal static void Remove(string target)
        {
            if (!target.StartsWith(Prefix, StringComparison.Ordinal)) throw new ArgumentException(nameof(target));
            if (!CredDelete(target, Generic, 0))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != NotFound) throw new Win32Exception(error);
            }
        }
    }
}
