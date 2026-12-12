using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Binary form of compiled UI assets: what a build ships instead of .uxml/.uss text. Loading a pack
/// copies tables and remaps names; nothing is parsed. Names are stored once in a string table because
/// interned ids differ between processes.
/// </summary>
public static class UiPack
{
    private const uint Magic = 0x4955584E; // "NXUI"
    private const int Version = 1;

    public static void Write(Stream output, IEnumerable<UiStyleSheet> sheets, IEnumerable<UxmlAsset> documents)
    {
        var names = new NameTable();
        using var bodyStream = new MemoryStream();
        using (var w = new BinaryWriter(bodyStream, Encoding.UTF8, true))
        {
            var sheetList = new List<UiStyleSheet>(sheets);
            var docList = new List<UxmlAsset>(documents);
            V(w, sheetList.Count);
            foreach (UiStyleSheet s in sheetList)
            {
                WriteSheet(w, s, names);
            }

            V(w, docList.Count);
            foreach (UxmlAsset d in docList)
            {
                WriteDocument(w, d, names);
            }
        }

        using var o = new BinaryWriter(output, Encoding.UTF8, true);
        o.Write(Magic);
        o.Write(Version);
        o.Write(names.List.Count);
        foreach (string n in names.List)
        {
            o.Write(n);
        }

        o.Write(bodyStream.ToArray());
    }

    /// <summary>Reads a pack into <paramref name="assets"/>.</summary>
    public static void Read(Stream input, UiAssets assets)
    {
        using var r = new BinaryReader(input, Encoding.UTF8, true);
        if (r.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("not a UI pack");
        }

        int version = r.ReadInt32();
        if (version != Version)
        {
            throw new InvalidDataException("UI pack version " + version + " is not supported");
        }

        int nameCount = r.ReadInt32();
        var map = new int[nameCount];
        for (int i = 0; i < nameCount; i++)
        {
            map[i] = UiNames.Intern(r.ReadString());
        }

        int sheetCount = V(r);
        var read = new List<UiStyleSheet>(sheetCount);
        for (int i = 0; i < sheetCount; i++)
        {
            read.Add(ReadSheet(r, map));
        }

        int docCount = V(r);
        for (int i = 0; i < docCount; i++)
        {
            assets.Add(ReadDocument(r, map));
        }

        assets.AddRange(read);
    }

    private sealed class NameTable
    {
        public readonly List<string> List = new();
        private readonly Dictionary<int, int> local = new();

        public int Map(int id)
        {
            if (id == UiNames.None)
            {
                return -1;
            }

            if (!local.TryGetValue(id, out int k))
            {
                k = List.Count;
                List.Add(UiNames.Get(id));
                local.Add(id, k);
            }

            return k;
        }
    }

    private static int Unmap(int[] map, int k) => k < 0 ? UiNames.None : map[k];

    /// <summary>Compact int (7-bit groups), for values from -1 up.</summary>
    private static void V(BinaryWriter w, int value) => w.Write7BitEncodedInt(value + 1);

    private static int V(BinaryReader r) => r.Read7BitEncodedInt() - 1;

    private static bool TokenHasName(UssTokenKind k) =>
        k is UssTokenKind.Ident or UssTokenKind.Url or UssTokenKind.Resource or UssTokenKind.String or UssTokenKind.Var;

    private static bool ValueHasName(StyleProp p) => p < StyleProp.Count && StyleProps.Get(p).Type == StyleValueType.Resource;

    /// <summary>A colour: channels that are exact n/255 (rgb(), hex) take one byte, others a float.</summary>
    private static void WriteColor(BinaryWriter w, Color4 c)
    {
        Span<float> ch = stackalloc float[] { c.R, c.G, c.B, c.A };
        int mask = 0;
        for (int k = 0; k < 4; k++)
        {
            if (ByteExact(ch[k]))
            {
                mask |= 1 << k;
            }
        }

        w.Write((byte)mask);
        for (int k = 0; k < 4; k++)
        {
            if ((mask & (1 << k)) != 0)
            {
                w.Write((byte)MathF.Round(ch[k] * 255f));
            }
            else
            {
                w.Write(ch[k]);
            }
        }
    }

    private static bool ByteExact(float v)
    {
        if (v is < 0 or > 1)
        {
            return false;
        }

        float b = MathF.Round(v * 255f);
        return b / 255f == v;
    }

    private static Color4 ReadColor(BinaryReader r)
    {
        int mask = r.ReadByte();
        Span<float> ch = stackalloc float[4];
        for (int k = 0; k < 4; k++)
        {
            ch[k] = (mask & (1 << k)) != 0 ? r.ReadByte() / 255f : r.ReadSingle();
        }

        return new Color4(ch[0], ch[1], ch[2], ch[3]);
    }

    // ------------------------------------------------------------------ sheets

    private static void WriteSheet(BinaryWriter w, UiStyleSheet s, NameTable names)
    {
        w.Write(s.Path);
        w.Write((byte)s.Tier);
        V(w, s.Imports.Count);
        foreach (string i in s.Imports)
        {
            w.Write(i);
        }

        // Only declarations parsed at resolve time (custom properties, var()) need their tokens.
        var keep = new List<UssToken>();
        var tokenStart = new int[s.DeclTotal];
        for (int d = 0; d < s.DeclTotal; d++)
        {
            ref Declaration decl = ref s.Decls[d];
            tokenStart[d] = keep.Count;
            if (decl.Value < 0)
            {
                for (int k = 0; k < decl.TokenCount; k++)
                {
                    keep.Add(s.Tokens[decl.TokenStart + k]);
                }
            }
        }

        V(w, keep.Count);
        for (int i = 0; i < keep.Count; i++)
        {
            UssToken t = keep[i];
            w.Write((byte)t.Kind);
            switch (t.Kind)
            {
                case UssTokenKind.Number:
                case UssTokenKind.Percent:
                    w.Write(t.Number);
                    break;
                case UssTokenKind.Dimension:
                    w.Write((byte)t.Unit);
                    w.Write(t.Number);
                    break;
                case UssTokenKind.Color:
                    WriteColor(w, t.Color);
                    break;
                case UssTokenKind.Var:
                    V(w, names.Map(t.Name));
                    V(w, t.Fallback);
                    break;
                case UssTokenKind.Comma:
                case UssTokenKind.Slash:
                    break;
                default:
                    V(w, names.Map(t.Name));
                    break;
            }
        }

        // Values are written with the declaration that owns them, so resource names can be remapped;
        // identical values (the same 12px radius in twenty rules) are stored once.
        var owner = new StyleProp[s.ValueTotal];
        for (int d = 0; d < s.DeclTotal; d++)
        {
            if (s.Decls[d].Value >= 0)
            {
                owner[s.Decls[d].Value] = s.Decls[d].Prop;
            }
        }

        var unique = new Dictionary<string, int>(StringComparer.Ordinal);
        var valueMap = new int[s.ValueTotal];
        using var values = new MemoryStream();
        using (var vw = new BinaryWriter(values, Encoding.UTF8, true))
        using (var one = new MemoryStream())
        using (var ow = new BinaryWriter(one, Encoding.UTF8, true))
        {
            for (int i = 0; i < s.ValueTotal; i++)
            {
                one.SetLength(0);
                bool resource = ValueHasName(owner[i]);
                ow.Write(resource);
                WriteValue(ow, s.Values[i], resource, names);
                ow.Flush();
                string key = Convert.ToHexString(one.GetBuffer(), 0, (int)one.Length);
                if (!unique.TryGetValue(key, out int index))
                {
                    index = unique.Count;
                    unique.Add(key, index);
                    vw.Write(one.GetBuffer(), 0, (int)one.Length);
                }

                valueMap[i] = index;
            }
        }

        V(w, unique.Count);
        w.Write(values.ToArray());

        V(w, s.DeclTotal);
        for (int i = 0; i < s.DeclTotal; i++)
        {
            ref Declaration d = ref s.Decls[i];
            w.Write((byte)d.Prop);
            w.Write(d.HasVar);
            V(w, names.Map(d.Name));
            V(w, tokenStart[i]);
            V(w, d.Value < 0 ? d.TokenCount : 0);
            V(w, d.Value < 0 ? -1 : valueMap[d.Value]);
            V(w, d.Line);
        }

        V(w, s.RuleTotal);
        for (int i = 0; i < s.RuleTotal; i++)
        {
            V(w, s.Rules[i].DeclStart);
            V(w, s.Rules[i].DeclCount);
            V(w, s.Rules[i].Line);
        }

        V(w, s.SelectorTotal);
        for (int i = 0; i < s.SelectorTotal; i++)
        {
            ref ComplexSelector c = ref s.Selectors[i];
            V(w, c.PartStart);
            V(w, c.PartCount);
            V(w, c.Specificity);
            V(w, c.Rule);
            V(w, c.Order);
        }

        V(w, s.PartTotal);
        for (int i = 0; i < s.PartTotal; i++)
        {
            ref SelectorPart p = ref s.Parts[i];
            V(w, names.Map(p.Type));
            V(w, names.Map(p.Name));
            V(w, p.ClassStart);
            V(w, p.ClassCount);
            w.Write((ushort)p.On);
            w.Write((ushort)p.Off);
            w.Write(p.Root);
            w.Write(p.Never);
            w.Write((byte)p.ToLeft);
        }

        V(w, s.PartClassTotal);
        for (int i = 0; i < s.PartClassTotal; i++)
        {
            V(w, names.Map(s.PartClasses[i]));
        }
    }

    private static void WriteValue(BinaryWriter w, in StyleValue v, bool resource, NameTable names)
    {
        int flags = (v.Initial ? 1 : 0) | (v.X != 0 ? 2 : 0) | (v.Y != 0 ? 4 : 0) | (v.Z != 0 ? 8 : 0) | (v.UX != 0 || v.UY != 0 ? 16 : 0) |
                    (v.I != 0 || v.J != 0 ? 32 : 0) | (v.Color != default ? 64 : 0) | (v.Count != 0 ? 128 : 0);
        w.Write((byte)flags);
        if ((flags & 2) != 0) w.Write(v.X);
        if ((flags & 4) != 0) w.Write(v.Y);
        if ((flags & 8) != 0) w.Write(v.Z);
        if ((flags & 16) != 0) w.Write((byte)((int)v.UX | ((int)v.UY << 4)));
        if ((flags & 32) != 0)
        {
            V(w, resource ? names.Map(v.I) : v.I);
            w.Write(v.J);
        }

        if ((flags & 64) != 0) WriteColor(w, v.Color);
        if ((flags & 128) != 0)
        {
            w.Write(v.Count);
            for (int k = 0; k < v.Count; k++)
            {
                w.Write(v.Times[k]);
                V(w, v.Ids[k]);
            }
        }
    }

    private static UiStyleSheet ReadSheet(BinaryReader r, int[] map)
    {
        var s = new UiStyleSheet(r.ReadString()) { Tier = (SheetTier)r.ReadByte() };
        int imports = V(r);
        for (int i = 0; i < imports; i++)
        {
            s.imports.Add(r.ReadString());
        }

        s.TokenTotal = V(r);
        s.Tokens = new UssToken[Math.Max(1, s.TokenTotal)];
        for (int i = 0; i < s.TokenTotal; i++)
        {
            var t = new UssToken { Kind = (UssTokenKind)r.ReadByte(), Fallback = -1 };
            switch (t.Kind)
            {
                case UssTokenKind.Number:
                case UssTokenKind.Percent:
                    t.Number = r.ReadSingle();
                    break;
                case UssTokenKind.Dimension:
                    t.Unit = (DimUnit)r.ReadByte();
                    t.Number = r.ReadSingle();
                    break;
                case UssTokenKind.Color:
                    t.Color = ReadColor(r);
                    break;
                case UssTokenKind.Var:
                    t.Name = Unmap(map, V(r));
                    t.Fallback = V(r);
                    break;
                case UssTokenKind.Comma:
                case UssTokenKind.Slash:
                    break;
                default:
                    t.Name = Unmap(map, V(r));
                    break;
            }

            s.Tokens[i] = t;
        }

        s.ValueTotal = V(r);
        s.Values = new StyleValue[Math.Max(1, s.ValueTotal)];
        for (int i = 0; i < s.ValueTotal; i++)
        {
            bool resource = r.ReadBoolean();
            var v = new StyleValue();
            int flags = r.ReadByte();
            v.Initial = (flags & 1) != 0;
            if ((flags & 2) != 0) v.X = r.ReadSingle();
            if ((flags & 4) != 0) v.Y = r.ReadSingle();
            if ((flags & 8) != 0) v.Z = r.ReadSingle();
            if ((flags & 16) != 0)
            {
                int u = r.ReadByte();
                v.UX = (Unit)(u & 15);
                v.UY = (Unit)(u >> 4);
            }

            if ((flags & 32) != 0)
            {
                int raw = V(r);
                v.I = resource ? Unmap(map, raw) : raw;
                v.J = r.ReadByte();
            }

            if ((flags & 64) != 0) v.Color = ReadColor(r);
            if ((flags & 128) != 0)
            {
                v.Count = r.ReadByte();
                for (int k = 0; k < v.Count; k++)
                {
                    v.Times[k] = r.ReadSingle();
                    v.Ids[k] = V(r);
                }
            }

            s.Values[i] = v;
        }

        s.DeclTotal = V(r);
        s.Decls = new Declaration[Math.Max(1, s.DeclTotal)];
        for (int i = 0; i < s.DeclTotal; i++)
        {
            var d = new Declaration { Prop = (StyleProp)r.ReadByte(), HasVar = r.ReadBoolean() };
            d.Name = Unmap(map, V(r));
            d.TokenStart = V(r);
            d.TokenCount = V(r);
            d.Value = V(r);
            d.Line = V(r);
            s.Decls[i] = d;
        }

        s.RuleTotal = V(r);
        s.Rules = new RuleBlock[Math.Max(1, s.RuleTotal)];
        for (int i = 0; i < s.RuleTotal; i++)
        {
            s.Rules[i] = new RuleBlock { DeclStart = V(r), DeclCount = V(r), Line = V(r) };
        }

        s.SelectorTotal = V(r);
        s.Selectors = new ComplexSelector[Math.Max(1, s.SelectorTotal)];
        for (int i = 0; i < s.SelectorTotal; i++)
        {
            s.Selectors[i] = new ComplexSelector
            {
                PartStart = V(r), PartCount = V(r), Specificity = V(r), Rule = V(r), Order = V(r),
            };
        }

        s.PartTotal = V(r);
        s.Parts = new SelectorPart[Math.Max(1, s.PartTotal)];
        for (int i = 0; i < s.PartTotal; i++)
        {
            var p = new SelectorPart { Type = Unmap(map, V(r)), Name = Unmap(map, V(r)) };
            p.ClassStart = V(r);
            p.ClassCount = V(r);
            p.On = (PseudoState)r.ReadUInt16();
            p.Off = (PseudoState)r.ReadUInt16();
            p.Root = r.ReadBoolean();
            p.Never = r.ReadBoolean();
            p.ToLeft = (Combinator)r.ReadByte();
            s.Parts[i] = p;
        }

        s.PartClassTotal = V(r);
        s.PartClasses = new int[Math.Max(1, s.PartClassTotal)];
        for (int i = 0; i < s.PartClassTotal; i++)
        {
            s.PartClasses[i] = Unmap(map, V(r));
        }

        s.BuildIndex();
        return s;
    }

    // ------------------------------------------------------------------ documents

    private static void WriteDocument(BinaryWriter w, UxmlAsset d, NameTable names)
    {
        w.Write(d.Path);
        V(w, d.NodeTotal);
        for (int i = 0; i < d.NodeTotal; i++)
        {
            ref UxmlNode n = ref d.Nodes[i];
            V(w, names.Map(n.Type));
            V(w, names.Map(n.Local));
            V(w, n.Parent);
            V(w, n.End);
            V(w, names.Map(n.Name));
            V(w, n.ClassStart);
            V(w, n.ClassCount);
            V(w, n.AttrStart);
            V(w, n.AttrCount);
            V(w, n.SheetStart);
            V(w, n.SheetCount);
            V(w, n.Template);
            V(w, n.Inline);
            V(w, n.Line);
        }

        V(w, d.ClassTotal);
        for (int i = 0; i < d.ClassTotal; i++)
        {
            V(w, names.Map(d.Classes[i]));
        }

        V(w, d.AttrTotal);
        for (int i = 0; i < d.AttrTotal; i++)
        {
            V(w, names.Map(d.Attrs[i].Key));
            w.Write(d.Attrs[i].Value);
        }

        V(w, d.SheetTotal);
        for (int i = 0; i < d.SheetTotal; i++)
        {
            w.Write(d.Sheets[i]);
        }

        V(w, d.RootSheetStart);
        V(w, d.RootSheetCount);
        V(w, d.Templates.Count);
        foreach (UxmlTemplateRef t in d.Templates)
        {
            w.Write(t.Name);
            w.Write(t.Path);
        }

        V(w, d.Inline.Count);
        foreach (UiStyleSheet s in d.Inline)
        {
            WriteSheet(w, s, names);
        }
    }

    private static UxmlAsset ReadDocument(BinaryReader r, int[] map)
    {
        var d = new UxmlAsset(r.ReadString());
        d.NodeTotal = V(r);
        d.Nodes = new UxmlNode[Math.Max(1, d.NodeTotal)];
        for (int i = 0; i < d.NodeTotal; i++)
        {
            d.Nodes[i] = new UxmlNode
            {
                Type = Unmap(map, V(r)),
                Local = Unmap(map, V(r)),
                Parent = V(r),
                End = V(r),
                Name = Unmap(map, V(r)),
                ClassStart = V(r),
                ClassCount = V(r),
                AttrStart = V(r),
                AttrCount = V(r),
                SheetStart = V(r),
                SheetCount = V(r),
                Template = V(r),
                Inline = V(r),
                Line = V(r),
            };
        }

        d.ClassTotal = V(r);
        d.Classes = new int[Math.Max(1, d.ClassTotal)];
        for (int i = 0; i < d.ClassTotal; i++)
        {
            d.Classes[i] = Unmap(map, V(r));
        }

        d.AttrTotal = V(r);
        d.Attrs = new UxmlAttr[Math.Max(1, d.AttrTotal)];
        for (int i = 0; i < d.AttrTotal; i++)
        {
            d.Attrs[i] = new UxmlAttr { Key = Unmap(map, V(r)), Value = r.ReadString() };
        }

        d.SheetTotal = V(r);
        d.Sheets = new string[Math.Max(1, d.SheetTotal)];
        for (int i = 0; i < d.SheetTotal; i++)
        {
            d.Sheets[i] = r.ReadString();
        }

        d.RootSheetStart = V(r);
        d.RootSheetCount = V(r);
        int templates = V(r);
        for (int i = 0; i < templates; i++)
        {
            d.Templates.Add(new UxmlTemplateRef { Name = r.ReadString(), Path = r.ReadString() });
        }

        int inline = V(r);
        for (int i = 0; i < inline; i++)
        {
            d.Inline.Add(ReadSheet(r, map));
        }

        return d;
    }
}
