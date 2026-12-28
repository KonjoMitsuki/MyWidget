using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace DesktopWidgets.Core
{
    [DataContract]
    internal sealed class Appearance
    {
        // Null fields inherit independently. Empty Font means the Windows system font.
        [DataMember(EmitDefaultValue = false)] public string Theme;
        [DataMember(EmitDefaultValue = false)] public string Background;
        [DataMember(EmitDefaultValue = false)] public int? Radius;
        [DataMember(EmitDefaultValue = false)] public int? Transparency;
        [DataMember(EmitDefaultValue = false)] public string Font;
        [DataMember(EmitDefaultValue = false)] public bool? Border;
        [DataMember(EmitDefaultValue = false)] public bool? Shadow;
        [DataMember(EmitDefaultValue = false)] public string Accent;
        [DataMember(EmitDefaultValue = false)] public bool? Animate;

        internal Appearance Copy() => (Appearance)MemberwiseClone();
        internal bool SameAs(Appearance other) => other != null && Theme == other.Theme &&
            Background == other.Background && Radius == other.Radius && Transparency == other.Transparency &&
            Font == other.Font && Border == other.Border && Shadow == other.Shadow &&
            Accent == other.Accent && Animate == other.Animate;
        internal Appearance Resolve(Appearance local = null) => new Appearance
        {
            Theme = local?.Theme ?? Theme ?? "System",
            Background = local?.Background ?? Background ?? "Tinted",
            Radius = local?.Radius ?? Radius ?? 20,
            Transparency = local?.Transparency ?? Transparency ?? 0,
            Font = local?.Font ?? Font ?? "",
            Border = local?.Border ?? Border ?? true,
            Shadow = local?.Shadow ?? Shadow ?? false,
            Accent = local?.Accent ?? Accent ?? "#087E76",
            Animate = local?.Animate ?? Animate ?? true
        };
    }

    [DataContract]
    internal sealed class Placement
    {
        [DataMember(IsRequired = true)] public string InstanceId = Guid.NewGuid().ToString("N");
        [DataMember(IsRequired = true)] public string PluginId = "";
        [DataMember] public string Label = "";
        [DataMember(IsRequired = true)] public Position Position = new Position();
        [DataMember(IsRequired = true)] public bool Enabled = true;
        [DataMember] public bool Locked;
        [DataMember] public bool ClickThrough = false;
        [DataMember] public Appearance Look = new Appearance();
        [DataMember] public Dictionary<string, string> Settings = new Dictionary<string, string>();

        internal Placement Copy(bool duplicate = false)
        {
            var result = (Placement)MemberwiseClone();
            result.Position = Position.Copy();
            result.Look = Look.Copy();
            result.Settings = new Dictionary<string, string>(Settings);
            if (duplicate)
            {
                result.InstanceId = Guid.NewGuid().ToString("N");
                result.Position.X += 24;
                result.Position.Y += 24;
                result.Locked = false;
            }
            return result;
        }
    }

    [DataContract]
    internal sealed class Layout
    {
        [DataMember(IsRequired = true)] public int Version = 1;
        [DataMember(IsRequired = true)] public Appearance Look = new Appearance();
        [DataMember(IsRequired = true)] public List<Placement> Items = new List<Placement>();
        [DataMember] public int Grid = 8;
        [DataMember] public bool Align = true;

        internal Placement Find(string id) => Items.FirstOrDefault(p => p.InstanceId == id);
        internal Layout Copy()
        {
            var result = (Layout)MemberwiseClone();
            result.Look = Look.Copy();
            result.Items = Items.Select(p => p.Copy()).ToList();
            return result;
        }
    }

    [DataContract]
    internal sealed class Preferences
    {
        [DataMember(IsRequired = true)] public int Version = 1;
        [DataMember] public bool BottomOnly = false;
        [DataMember] public bool Shortcuts = false;
        [DataMember] public bool BatterySaver = true;
        [DataMember] public Dictionary<string, string> Trusted = new Dictionary<string, string>();
        [DataMember] public List<string> Disabled = new List<string>();
    }

    // A drag is a single transaction. UI state (visibility, shortcuts, trust) is never replayed.
    internal sealed class LayoutHistory
    {
        private const int Limit = 32;
        private sealed class Entry
        {
            internal Layout Value;
            internal bool Import;
        }
        private readonly List<Entry> undo = new List<Entry>();
        private readonly List<Entry> redo = new List<Entry>();
        internal Layout Current { get; private set; }
        internal bool CanUndo => undo.Count != 0;
        internal bool CanRedo => redo.Count != 0;
        internal LayoutHistory(Layout initial) { Current = initial; }

        internal void Change(Action<Layout> change)
        {
            var next = Current.Copy();
            change(next);
            Replace(next, false);
        }

        internal void Replace(Layout next, bool import = true)
        {
            Validation.CheckLayout(next);
            undo.Add(new Entry { Value = Current, Import = import });
            if (undo.Count > Limit) undo.RemoveAt(0);
            redo.Clear();
            Current = next;
        }

        internal bool Step(bool forward)
        {
            var from = forward ? redo : undo;
            var to = forward ? undo : redo;
            if (from.Count == 0) return false;
            var entry = from[from.Count - 1];
            // Undoing a resize should never reset a widget's newer preferences or counter.
            // Import is different: it explicitly replaces the settings in the layout file.
            if (!entry.Import)
            {
                foreach (var placement in entry.Value.Items)
                {
                    var live = Current.Find(placement.InstanceId);
                    if (live != null && live.PluginId == placement.PluginId)
                        placement.Settings = new Dictionary<string, string>(live.Settings);
                }
            }
            to.Add(new Entry { Value = Current, Import = entry.Import });
            Current = entry.Value;
            from.RemoveAt(from.Count - 1);
            return true;
        }
    }
}
