using System;
using System.Collections.Generic;
using System.Reflection;
using DesktopWidgets.Api;
using DesktopWidgets.Core;

namespace DesktopWidgets
{
    internal sealed class PluginFactory
    {
        // Loading an assembly again does not unload the previous one on .NET Framework.
        // Reuse its type, but never its widget object or a previous trust decision.
        private readonly Dictionary<string, Type> types = new Dictionary<string, Type>();

        internal IWidget Create(PluginEntry entry, Preferences preferences)
        {
            Validation.Require(entry.Active(preferences), "この DLL は有効になっていません。");
            if (!types.TryGetValue(entry.Fingerprint, out var type))
            {
                try
                {
                    var assembly = Assembly.Load(entry.ApprovedImage(preferences));
                    type = assembly.GetType(entry.Info.EntryType, true, false);
                    Validation.Require(type.Assembly == assembly && type.IsPublic && !type.IsAbstract &&
                        typeof(IWidget).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null,
                        "公開された IWidget クラスが必要です。");
                    types.Add(entry.Fingerprint, type);
                }
                catch (Exception ex)
                {
                    entry.Error = "DLL を読み込めません（" + ex.GetType().Name + "）。";
                    throw;
                }
            }
            return (IWidget)Activator.CreateInstance(type);
        }
    }
}
