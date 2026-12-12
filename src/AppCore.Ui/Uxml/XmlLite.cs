using System;
using System.Collections.Generic;
using System.Text;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// A small XML reader for UXML: elements, attributes, namespaces, comments and entities, with line
/// numbers. Text content is ignored (UXML has none). Keeps System.Xml out of shipped builds.
/// </summary>
internal static class XmlLite
{
    public struct Attr
    {
        public string Name;
        public string Value;
        public int Line, Column;
    }

    public sealed class Element
    {
        public string Prefix = "";
        public string Local = "";
        /// <summary>Namespace URI the prefix maps to ("" when none).</summary>
        public string Namespace = "";
        public readonly List<Attr> Attrs = new();
        public readonly List<Element> Children = new();
        public int Line, Column;

        public string? Get(string name)
        {
            foreach (Attr a in Attrs)
            {
                if (a.Name == name)
                {
                    return a.Value;
                }
            }

            return null;
        }
    }

    /// <summary>Parses a document; null with an error when it is not well-formed.</summary>
    public static Element? Parse(string text, Action<int, int, string> error)
    {
        var r = new Reader(text, error);
        return r.Document();
    }

    private sealed class Reader
    {
        private readonly string s;
        private readonly Action<int, int, string> error;
        private int pos;
        private int line = 1, lineStart;
        private readonly List<Dictionary<string, string>> scopes = new();

        public Reader(string s, Action<int, int, string> error)
        {
            this.s = s;
            this.error = error;
        }

        private void Fail(string message) => error(line, pos - lineStart + 1, message);

        private void Advance(int n)
        {
            for (int k = 0; k < n && pos < s.Length; k++, pos++)
            {
                if (s[pos] == '\n')
                {
                    line++;
                    lineStart = pos + 1;
                }
            }
        }

        private bool At(string token) => string.CompareOrdinal(s, pos, token, 0, token.Length) == 0;

        private bool SkipUntil(string end)
        {
            int i = s.IndexOf(end, pos, StringComparison.Ordinal);
            if (i < 0)
            {
                Fail("expected '" + end + "'");
                return false;
            }

            Advance(i + end.Length - pos);
            return true;
        }

        private void SkipSpace()
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos]))
            {
                Advance(1);
            }
        }

        /// <summary>Skips text, comments, processing instructions and doctype up to the next tag.</summary>
        private bool SkipMisc()
        {
            while (pos < s.Length)
            {
                if (At("<!--"))
                {
                    if (!SkipUntil("-->"))
                    {
                        return false;
                    }
                }
                else if (At("<?"))
                {
                    if (!SkipUntil("?>"))
                    {
                        return false;
                    }
                }
                else if (At("<![CDATA["))
                {
                    if (!SkipUntil("]]>"))
                    {
                        return false;
                    }
                }
                else if (At("<!"))
                {
                    if (!SkipUntil(">"))
                    {
                        return false;
                    }
                }
                else if (s[pos] == '<')
                {
                    return true;
                }
                else
                {
                    Advance(1);
                }
            }

            return true;
        }

        public Element? Document()
        {
            if (s.Length > 0 && s[0] == '﻿')
            {
                pos = 1;
            }

            if (!SkipMisc() || pos >= s.Length)
            {
                Fail("no root element");
                return null;
            }

            Element? root = ElementAt();
            if (root == null)
            {
                return null;
            }

            if (!SkipMisc())
            {
                return null;
            }

            if (pos < s.Length)
            {
                Fail("content after the root element");
                return null;
            }

            return root;
        }

        private string Name()
        {
            int st = pos;
            while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] is ':' or '-' or '_' or '.'))
            {
                pos++;
            }

            return s.Substring(st, pos - st);
        }

        private Element? ElementAt()
        {
            // at '<'
            var e = new Element { Line = line, Column = pos - lineStart + 1 };
            Advance(1);
            string qname = Name();
            if (qname.Length == 0)
            {
                Fail("expected an element name");
                return null;
            }

            var scope = new Dictionary<string, string>();
            scopes.Add(scope);
            try
            {
                while (true)
                {
                    SkipSpace();
                    if (pos >= s.Length)
                    {
                        Fail("unterminated tag <" + qname + ">");
                        return null;
                    }

                    if (At("/>"))
                    {
                        Advance(2);
                        Resolve(e, qname);
                        return e;
                    }

                    if (s[pos] == '>')
                    {
                        Advance(1);
                        break;
                    }

                    int aLine = line, aCol = pos - lineStart + 1;
                    string an = Name();
                    if (an.Length == 0)
                    {
                        Fail("unexpected '" + s[pos] + "' in <" + qname + ">");
                        return null;
                    }

                    SkipSpace();
                    if (pos >= s.Length || s[pos] != '=')
                    {
                        Fail("expected '=' after " + an);
                        return null;
                    }

                    Advance(1);
                    SkipSpace();
                    if (pos >= s.Length || (s[pos] != '"' && s[pos] != '\''))
                    {
                        Fail("expected a quoted value for " + an);
                        return null;
                    }

                    char q = s[pos];
                    int close = s.IndexOf(q, pos + 1);
                    if (close < 0)
                    {
                        Fail("unterminated value of " + an);
                        return null;
                    }

                    string raw = s.Substring(pos + 1, close - pos - 1);
                    Advance(close + 1 - pos);
                    string value = Decode(raw);
                    if (an == "xmlns")
                    {
                        scope[""] = value;
                    }
                    else if (an.StartsWith("xmlns:", StringComparison.Ordinal))
                    {
                        scope[an.Substring(6)] = value;
                    }
                    else
                    {
                        e.Attrs.Add(new Attr { Name = an, Value = value, Line = aLine, Column = aCol });
                    }
                }

                Resolve(e, qname);
                while (true)
                {
                    if (!SkipMisc())
                    {
                        return null;
                    }

                    if (pos >= s.Length)
                    {
                        Fail("missing </" + qname + ">");
                        return null;
                    }

                    if (At("</"))
                    {
                        Advance(2);
                        string end = Name();
                        SkipSpace();
                        if (end != qname || pos >= s.Length || s[pos] != '>')
                        {
                            Fail("expected </" + qname + ">");
                            return null;
                        }

                        Advance(1);
                        return e;
                    }

                    Element? child = ElementAt();
                    if (child == null)
                    {
                        return null;
                    }

                    e.Children.Add(child);
                }
            }
            finally
            {
                scopes.RemoveAt(scopes.Count - 1);
            }
        }

        private void Resolve(Element e, string qname)
        {
            int colon = qname.IndexOf(':');
            e.Prefix = colon < 0 ? "" : qname.Substring(0, colon);
            e.Local = colon < 0 ? qname : qname.Substring(colon + 1);
            e.Namespace = Lookup(e.Prefix);
        }

        private string Lookup(string prefix)
        {
            for (int k = scopes.Count - 1; k >= 0; k--)
            {
                if (scopes[k].TryGetValue(prefix, out string? ns))
                {
                    return ns;
                }
            }

            return "";
        }

        private string Decode(string raw)
        {
            if (raw.IndexOf('&') < 0)
            {
                return raw;
            }

            var b = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] != '&')
                {
                    b.Append(raw[i]);
                    continue;
                }

                int semi = raw.IndexOf(';', i);
                if (semi < 0)
                {
                    b.Append('&');
                    continue;
                }

                string ent = raw.Substring(i + 1, semi - i - 1);
                switch (ent)
                {
                    case "amp": b.Append('&'); break;
                    case "lt": b.Append('<'); break;
                    case "gt": b.Append('>'); break;
                    case "quot": b.Append('"'); break;
                    case "apos": b.Append('\''); break;
                    default:
                        if (ent.StartsWith("#x", StringComparison.OrdinalIgnoreCase) &&
                            int.TryParse(ent.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out int hx))
                        {
                            b.Append(char.ConvertFromUtf32(hx));
                        }
                        else if (ent.StartsWith('#') && int.TryParse(ent.AsSpan(1), out int dec))
                        {
                            b.Append(char.ConvertFromUtf32(dec));
                        }
                        else
                        {
                            Fail("unknown entity &" + ent + ";");
                            b.Append('&').Append(ent).Append(';');
                        }

                        break;
                }

                i = semi;
            }

            return b.ToString();
        }
    }
}
