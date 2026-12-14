using System;
using System.Globalization;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// USS parser and compiler: text in, <see cref="UiStyleSheet"/> out. Never throws on bad input: errors
/// become diagnostics and the faulty rule or declaration is skipped, as browsers and UI Toolkit do.
/// </summary>
public static class UssParser
{
    public static UiStyleSheet Parse(string text, string path = "")
    {
        var sheet = new UiStyleSheet(path);
        var p = new Reader(text, sheet);
        p.ParseSheet();
        sheet.BuildIndex();
        return sheet;
    }

    /// <summary>An inline style (the style attribute of UXML): declarations only, compiled as one rule without selectors.</summary>
    public static UiStyleSheet ParseInline(string text, string path = "")
    {
        var sheet = new UiStyleSheet(path);
        var p = new Reader(text, sheet);
        int rule = sheet.AddRule(new RuleBlock { DeclStart = sheet.DeclTotal, Line = 1 });
        p.ParseDeclarations(rule, false);
        sheet.BuildIndex();
        return sheet;
    }

    private ref struct Reader
    {
        private readonly ReadOnlySpan<char> s;
        private readonly UiStyleSheet sheet;
        private int pos;
        private int order;
        private int lineAt, line, col;

        public Reader(string text, UiStyleSheet sheet)
        {
            s = text;
            this.sheet = sheet;
            pos = 0;
            order = 0;
            lineAt = 0;
            line = 1;
            col = 1;
        }

        // ------------------------------------------------------------ positions

        private (int line, int col) LineCol(int at)
        {
            // Positions are asked mostly in increasing order: continue from the last answer.
            if (at < lineAt)
            {
                lineAt = 0;
                line = 1;
                col = 1;
            }

            for (; lineAt < at && lineAt < s.Length; lineAt++)
            {
                if (s[lineAt] == '\n')
                {
                    line++;
                    col = 1;
                }
                else
                {
                    col++;
                }
            }

            return (line, col);
        }

        private void Error(int at, string message, DiagnosticSeverity severity = DiagnosticSeverity.Error)
        {
            (int line, int col) = LineCol(at);
            sheet.Diagnostic(line, col, severity, message);
        }

        private void SkipSpaceAndComments()
        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (char.IsWhiteSpace(c))
                {
                    pos++;
                }
                else if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '*')
                {
                    int end = s.Slice(pos + 2).IndexOf("*/".AsSpan());
                    if (end < 0)
                    {
                        Error(pos, "unterminated comment");
                        pos = s.Length;
                        return;
                    }

                    pos += end + 4;
                }
                else
                {
                    return;
                }
            }
        }

        /// <summary>Index of the first <paramref name="stop"/> char at depth 0 (outside strings, comments and parentheses), or -1.</summary>
        private int FindStop(int from, ReadOnlySpan<char> stop)
        {
            int depth = 0;
            for (int i = from; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\'')
                {
                    int end = s.Slice(i + 1).IndexOf(c);
                    if (end < 0)
                    {
                        return -1;
                    }

                    i += end + 1;
                }
                else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    int end = s.Slice(i + 2).IndexOf("*/".AsSpan());
                    if (end < 0)
                    {
                        return -1;
                    }

                    i += end + 3;
                }
                else if (depth == 0 && stop.IndexOf(c) >= 0)
                {
                    return i;
                }
                else if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth = Math.Max(0, depth - 1);
                }
            }

            return -1;
        }

        /// <summary>Skips a {...} block starting at or after pos, respecting nesting.</summary>
        private void SkipBlock()
        {
            int depth = 0;
            while (pos < s.Length)
            {
                int i = FindStop(pos, "{}");
                if (i < 0)
                {
                    pos = s.Length;
                    return;
                }

                pos = i + 1;
                if (s[i] == '{')
                {
                    depth++;
                }
                else if (--depth <= 0)
                {
                    return;
                }
            }
        }

        // ------------------------------------------------------------ sheet

        public void ParseSheet()
        {
            while (true)
            {
                SkipSpaceAndComments();
                if (pos >= s.Length)
                {
                    return;
                }

                if (s[pos] == '@')
                {
                    ParseAtRule();
                    continue;
                }

                if (s[pos] == '}')
                {
                    Error(pos, "unexpected '}'");
                    pos++;
                    continue;
                }

                int open = FindStop(pos, "{};");
                if (open < 0 || s[open] != '{')
                {
                    Error(pos, "expected '{' after the selector");
                    if (open < 0)
                    {
                        return;
                    }

                    pos = open + 1;
                    continue;
                }

                int selectorStart = pos;
                int selectorsBefore = sheet.SelectorTotal;
                int partsBefore = sheet.PartTotal;
                int classesBefore = sheet.PartClassTotal;
                (int line, _) = LineCol(selectorStart);
                int rule = sheet.AddRule(new RuleBlock { DeclStart = sheet.DeclTotal, Line = line });
                bool ok = ParseSelectorList(selectorStart, open, rule);
                pos = open + 1;
                if (!ok)
                {
                    // Drop the whole rule: an invalid selector list invalidates it (CSS).
                    sheet.SelectorTotal = selectorsBefore;
                    sheet.PartTotal = partsBefore;
                    sheet.PartClassTotal = classesBefore;
                    pos = open;
                    SkipBlock();
                    sheet.RuleTotal--;
                    continue;
                }

                ParseDeclarations(rule, true);
            }
        }

        private void ParseAtRule()
        {
            int start = pos;
            pos++;
            int nameStart = pos;
            while (pos < s.Length && IsIdentChar(s[pos]))
            {
                pos++;
            }

            ReadOnlySpan<char> name = s.Slice(nameStart, pos - nameStart);
            int stop = FindStop(pos, ";{");
            if (name.SequenceEqual("import"))
            {
                int end = stop < 0 ? s.Length : stop;
                string? target = ReadImportTarget(s.Slice(pos, end - pos));
                if (target == null)
                {
                    Error(start, "expected @import url(\"...\") or @import \"...\"");
                }
                else
                {
                    sheet.imports.Add(target);
                }

                pos = end;
                if (stop >= 0 && s[stop] == '{')
                {
                    SkipBlock();
                }
                else if (stop >= 0)
                {
                    pos = stop + 1;
                }

                return;
            }

            Error(start, "unsupported at-rule @" + name.ToString(), DiagnosticSeverity.Warning);
            if (stop < 0)
            {
                pos = s.Length;
            }
            else if (s[stop] == '{')
            {
                pos = stop;
                SkipBlock();
            }
            else
            {
                pos = stop + 1;
            }
        }

        private static string? ReadImportTarget(ReadOnlySpan<char> v)
        {
            v = v.Trim();
            if (v.StartsWith("url(") && v.EndsWith(")"))
            {
                v = v.Slice(4, v.Length - 5).Trim();
            }

            if (v.Length >= 2 && (v[0] == '"' || v[0] == '\'') && v[^1] == v[0])
            {
                v = v.Slice(1, v.Length - 2);
            }

            return v.IsEmpty ? null : v.ToString();
        }

        // ------------------------------------------------------------ selectors

        private bool ParseSelectorList(int start, int end, int rule)
        {
            int i = start;
            bool any = false;
            while (i < end)
            {
                int comma = s.Slice(i, end - i).IndexOf(',');
                int stop = comma < 0 ? end : i + comma;
                if (!ParseComplex(i, stop, rule))
                {
                    return false;
                }

                any = true;
                i = stop + 1;
                if (comma < 0)
                {
                    break;
                }
            }

            if (!any)
            {
                Error(start, "empty selector");
            }

            return any;
        }

        private bool ParseComplex(int start, int end, int rule)
        {
            int i = start;
            int firstPart = sheet.PartTotal;
            int ids = 0, classes = 0, types = 0;
            Combinator pending = Combinator.None;
            bool sawSpace = false;
            while (true)
            {
                // separators
                while (i < end && (char.IsWhiteSpace(s[i]) || s[i] == '/' && i + 1 < end && s[i + 1] == '*'))
                {
                    if (s[i] == '/')
                    {
                        int close = s.Slice(i + 2, end - i - 2).IndexOf("*/".AsSpan());
                        i = close < 0 ? end : i + close + 4;
                    }
                    else
                    {
                        i++;
                    }

                    sawSpace = true;
                }

                if (i >= end)
                {
                    break;
                }

                char c = s[i];
                if (c == '>')
                {
                    if (sheet.PartTotal == firstPart || pending == Combinator.Child)
                    {
                        Error(i, "unexpected '>'");
                        return false;
                    }

                    pending = Combinator.Child;
                    i++;
                    sawSpace = false;
                    continue;
                }

                if (c is '+' or '~' or '[')
                {
                    Error(i, "'" + c + "' selectors are not supported by UI Toolkit");
                    return false;
                }

                if (sheet.PartTotal > firstPart && pending == Combinator.None)
                {
                    if (!sawSpace)
                    {
                        Error(i, "unexpected '" + c + "' in selector");
                        return false;
                    }

                    pending = Combinator.Descendant;
                }

                var part = new SelectorPart { ToLeft = sheet.PartTotal == firstPart ? Combinator.None : pending, ClassStart = sheet.PartClassTotal };
                if (!ParseCompound(ref i, end, ref part, ref ids, ref classes, ref types))
                {
                    return false;
                }

                sheet.AddPart(part);
                pending = Combinator.None;
                sawSpace = false;
            }

            if (sheet.PartTotal == firstPart)
            {
                Error(start, "empty selector");
                return false;
            }

            if (pending != Combinator.None)
            {
                Error(end, "selector ends with a combinator");
                return false;
            }

            sheet.AddSelector(new ComplexSelector
            {
                PartStart = firstPart,
                PartCount = sheet.PartTotal - firstPart,
                Specificity = (Math.Min(ids, 255) << 16) | (Math.Min(classes, 255) << 8) | Math.Min(types, 255),
                Rule = rule,
                Order = order++,
            });
            return true;
        }

        private bool ParseCompound(ref int i, int end, ref SelectorPart part, ref int ids, ref int classes, ref int types)
        {
            int begin = i;
            if (s[i] == '*')
            {
                i++;
            }
            else if (IsIdentStart(s, i))
            {
                int st = i;
                while (i < end && IsIdentChar(s[i]))
                {
                    i++;
                }

                part.Type = UiNames.Intern(s.Slice(st, i - st));
                types++;
            }

            while (i < end)
            {
                char c = s[i];
                if (c is '.' or '#' or ':')
                {
                    int at = i;
                    i++;
                    if (c == ':' && i < end && s[i] == ':')
                    {
                        Error(at, "pseudo-elements are not supported");
                        return false;
                    }

                    int st = i;
                    while (i < end && IsIdentChar(s[i]))
                    {
                        i++;
                    }

                    if (i == st)
                    {
                        Error(at, "expected a name after '" + c + "'");
                        return false;
                    }

                    ReadOnlySpan<char> name = s.Slice(st, i - st);
                    if (c == '.')
                    {
                        part.ClassCount++;
                        sheet.AddPartClass(UiNames.Intern(name));
                        classes++;
                    }
                    else if (c == '#')
                    {
                        if (part.Name != 0)
                        {
                            part.Never = true;
                        }

                        part.Name = UiNames.Intern(name);
                        ids++;
                    }
                    else
                    {
                        classes++;
                        if (!Pseudo(name, ref part))
                        {
                            Error(at, "unknown pseudo-class :" + name.ToString(), DiagnosticSeverity.Warning);
                            part.Never = true;
                        }
                    }
                }
                else if (char.IsWhiteSpace(c) || c == '>' || c == '/')
                {
                    break;
                }
                else
                {
                    Error(i, "unexpected '" + c + "' in selector");
                    return false;
                }
            }

            if (i == begin)
            {
                Error(i, "expected a selector");
                return false;
            }

            return true;
        }

        private static bool Pseudo(ReadOnlySpan<char> name, ref SelectorPart part)
        {
            switch (name)
            {
                case "hover":
                    part.On |= PseudoState.Hover;
                    return true;
                case "active":
                    part.On |= PseudoState.Active;
                    return true;
                case "inactive":
                    part.Off |= PseudoState.Active;
                    return true;
                case "focus":
                    part.On |= PseudoState.Focus;
                    return true;
                case "checked":
                    part.On |= PseudoState.Checked;
                    return true;
                case "disabled":
                    part.On |= PseudoState.Disabled;
                    return true;
                case "enabled":
                    part.Off |= PseudoState.Disabled;
                    return true;
                case "selected":
                    // UI Toolkit keeps :selected as an alias of :checked.
                    part.On |= PseudoState.Checked;
                    return true;
                case "root":
                    part.Root = true;
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------ declarations

        /// <summary>Parses "name: value; ..." up to '}' (in a block) or the end of input.</summary>
        public void ParseDeclarations(int rule, bool inBlock)
        {
            Span<StyleDecl> expanded = stackalloc StyleDecl[StyleValues.MaxExpansion];
            while (true)
            {
                SkipSpaceAndComments();
                if (pos >= s.Length)
                {
                    if (inBlock)
                    {
                        Error(pos, "missing '}'");
                    }

                    break;
                }

                if (s[pos] == '}')
                {
                    if (inBlock)
                    {
                        pos++;
                        break;
                    }

                    Error(pos, "unexpected '}'");
                    pos++;
                    continue;
                }

                if (s[pos] == ';')
                {
                    pos++;
                    continue;
                }

                int declStart = pos;
                int stop = FindStop(pos, ";}");
                int end = stop < 0 ? s.Length : stop;
                int colon = s.Slice(pos, end - pos).IndexOf(':');
                if (colon < 0)
                {
                    Error(declStart, "expected 'property: value'");
                    pos = end;
                    if (stop >= 0 && s[stop] == ';')
                    {
                        pos++;
                    }

                    continue;
                }

                ReadOnlySpan<char> name = s.Slice(pos, colon).Trim();
                int valueStart = pos + colon + 1;
                pos = end;
                if (stop >= 0 && s[stop] == ';')
                {
                    pos++;
                }

                ReadOnlySpan<char> raw = s.Slice(valueStart, end - valueStart);
                int bang = raw.LastIndexOf('!');
                if (bang >= 0 && raw.Slice(bang + 1).Trim().SequenceEqual("important"))
                {
                    Error(valueStart + bang, "!important is not supported by UI Toolkit; ignored", DiagnosticSeverity.Warning);
                    end = valueStart + bang;
                }

                CompileDeclaration(rule, name, declStart, valueStart, end, expanded);
            }

            ref RuleBlock r = ref sheet.Rules[rule];
            r.DeclCount = sheet.DeclTotal - r.DeclStart;
        }

        private void CompileDeclaration(int rule, ReadOnlySpan<char> name, int declStart, int valueStart, int valueEnd, scoped Span<StyleDecl> expanded)
        {
            (int line, _) = LineCol(declStart);
            bool custom = name.StartsWith("--");
            StyleProp prop = StyleProp.Custom;
            if (!custom && !StyleProps.TryFind(name, out prop))
            {
                if (StyleProps.IsKnownUnsupported(name))
                {
                    Error(declStart, "property '" + name.ToString() + "' is not supported yet; ignored", DiagnosticSeverity.Warning);
                }
                else
                {
                    Error(declStart, "unknown property '" + name.ToString() + "'", DiagnosticSeverity.Warning);
                }

                return;
            }

            int tokenStart = sheet.TokenTotal;
            bool hasVar = false;
            if (!Tokenize(valueStart, valueEnd, ref hasVar))
            {
                sheet.TokenTotal = tokenStart;
                return;
            }

            int tokenCount = sheet.TokenTotal - tokenStart;
            if (tokenCount == 0)
            {
                Error(declStart, "empty value for '" + name.ToString() + "'");
                return;
            }

            var d = new Declaration { Prop = prop, HasVar = hasVar, TokenStart = tokenStart, TokenCount = tokenCount, Value = -1, Line = line };
            if (custom)
            {
                d.Name = UiNames.Intern(name);
                sheet.AddDecl(d);
                return;
            }

            if (hasVar)
            {
                // Parsed after substitution, per element.
                sheet.AddDecl(d);
                return;
            }

            ReadOnlySpan<UssToken> tokens = sheet.TokenSpan(tokenStart, tokenCount);
            string? error;
            if (StyleProps.IsShorthand(prop))
            {
                int n = StyleValues.Expand(prop, tokens, expanded, out error);
                if (n < 0)
                {
                    Error(valueStart, name.ToString() + ": " + error);
                    return;
                }

                for (int k = 0; k < n; k++)
                {
                    Declaration lh = d;
                    lh.Prop = expanded[k].Prop;
                    lh.Value = sheet.AddValue(expanded[k].Value);
                    sheet.AddDecl(lh);
                }

                return;
            }

            if (!StyleValues.ParseLonghand(prop, tokens, out StyleValue v, out error))
            {
                Error(valueStart, name.ToString() + ": " + error);
                return;
            }

            d.Value = sheet.AddValue(v);
            sheet.AddDecl(d);
        }

        // ------------------------------------------------------------ value tokens

        private static bool IsIdentStart(ReadOnlySpan<char> s, int i)
        {
            char c = s[i];
            if (char.IsLetter(c) || c == '_')
            {
                return true;
            }

            return c == '-' && i + 1 < s.Length && (char.IsLetter(s[i + 1]) || s[i + 1] == '_' || s[i + 1] == '-');
        }

        private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '-' || c == '_';

        private bool Tokenize(int start, int end, ref bool hasVar)
        {
            int i = start;
            while (true)
            {
                while (i < end && (char.IsWhiteSpace(s[i]) || (s[i] == '/' && i + 1 < end && s[i + 1] == '*')))
                {
                    if (s[i] == '/')
                    {
                        int close = s.Slice(i + 2, end - i - 2).IndexOf("*/".AsSpan());
                        i = close < 0 ? end : i + close + 4;
                    }
                    else
                    {
                        i++;
                    }
                }

                if (i >= end)
                {
                    return true;
                }

                if (!NextToken(ref i, end, ref hasVar))
                {
                    return false;
                }
            }
        }

        private bool NextToken(ref int i, int end, ref bool hasVar)
        {
            char c = s[i];
            var t = new UssToken();
            if (c == ',')
            {
                t.Kind = UssTokenKind.Comma;
                i++;
                sheet.AddToken(t);
                return true;
            }

            if (c == '/')
            {
                t.Kind = UssTokenKind.Slash;
                i++;
                sheet.AddToken(t);
                return true;
            }

            if (c == '#')
            {
                int st = ++i;
                while (i < end && Uri.IsHexDigit(s[i]))
                {
                    i++;
                }

                if (!HexColor(s.Slice(st, i - st), out t.Color) || (i < end && IsIdentChar(s[i])))
                {
                    Error(st - 1, "invalid hex colour");
                    return false;
                }

                t.Kind = UssTokenKind.Color;
                sheet.AddToken(t);
                return true;
            }

            if (c == '"' || c == '\'')
            {
                int close = s.Slice(i + 1, end - i - 1).IndexOf(c);
                if (close < 0)
                {
                    Error(i, "unterminated string");
                    return false;
                }

                t.Kind = UssTokenKind.String;
                t.Name = UiNames.Intern(s.Slice(i + 1, close));
                i += close + 2;
                sheet.AddToken(t);
                return true;
            }

            if (char.IsDigit(c) || ((c == '.' || c == '+' || c == '-') && i + 1 < end && (char.IsDigit(s[i + 1]) || (s[i + 1] == '.' && i + 2 < end && char.IsDigit(s[i + 2])))))
            {
                return Number(ref i, end);
            }

            if (IsIdentStart(s, i))
            {
                int st = i;
                while (i < end && IsIdentChar(s[i]))
                {
                    i++;
                }

                ReadOnlySpan<char> word = s.Slice(st, i - st);
                if (i < end && s[i] == '(')
                {
                    return Function(word, st, ref i, end, ref hasVar);
                }

                t.Kind = UssTokenKind.Ident;
                t.Name = UiNames.Intern(word);
                sheet.AddToken(t);
                return true;
            }

            Error(i, "unexpected '" + c + "' in value");
            return false;
        }

        private bool Number(ref int i, int end)
        {
            int st = i;
            if (s[i] is '+' or '-')
            {
                i++;
            }

            while (i < end && (char.IsDigit(s[i]) || s[i] == '.'))
            {
                i++;
            }

            if (i + 1 < end && (s[i] is 'e' or 'E') && (char.IsDigit(s[i + 1]) || ((s[i + 1] is '+' or '-') && i + 2 < end && char.IsDigit(s[i + 2]))))
            {
                i += 2;
                while (i < end && char.IsDigit(s[i]))
                {
                    i++;
                }
            }

            if (!float.TryParse(s.Slice(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out float n))
            {
                Error(st, "invalid number");
                return false;
            }

            var t = new UssToken { Number = n };
            if (i < end && s[i] == '%')
            {
                i++;
                t.Kind = UssTokenKind.Percent;
            }
            else if (i < end && char.IsLetter(s[i]))
            {
                int us = i;
                while (i < end && char.IsLetter(s[i]))
                {
                    i++;
                }

                ReadOnlySpan<char> unit = s.Slice(us, i - us);
                t.Kind = UssTokenKind.Dimension;
                t.Unit = unit switch
                {
                    "px" => DimUnit.Px,
                    "s" => DimUnit.S,
                    "ms" => DimUnit.Ms,
                    "deg" => DimUnit.Deg,
                    "rad" => DimUnit.Rad,
                    "grad" => DimUnit.Grad,
                    "turn" => DimUnit.Turn,
                    _ => DimUnit.Unknown,
                };
                if (t.Unit == DimUnit.Unknown)
                {
                    Error(us, "unsupported unit '" + unit.ToString() + "'");
                    return false;
                }
            }
            else
            {
                t.Kind = UssTokenKind.Number;
            }

            sheet.AddToken(t);
            return true;
        }

        private bool Function(ReadOnlySpan<char> name, int at, ref int i, int end, ref bool hasVar)
        {
            int open = i;
            int close = FindStop(open + 1, ")");
            if (close < 0 || close >= end)
            {
                Error(at, "missing ')'");
                return false;
            }

            ReadOnlySpan<char> args = s.Slice(open + 1, close - open - 1);
            i = close + 1;
            var t = new UssToken();
            switch (name)
            {
                case "rgb":
                case "rgba":
                    if (!RgbColor(args, out t.Color))
                    {
                        Error(at, "invalid " + name.ToString() + "(...)");
                        return false;
                    }

                    t.Kind = UssTokenKind.Color;
                    sheet.AddToken(t);
                    return true;

                case "url":
                case "resource":
                {
                    ReadOnlySpan<char> v = args.Trim();
                    if (v.Length >= 2 && (v[0] == '"' || v[0] == '\'') && v[^1] == v[0])
                    {
                        v = v.Slice(1, v.Length - 2);
                    }

                    t.Kind = name.SequenceEqual("url") ? UssTokenKind.Url : UssTokenKind.Resource;
                    // a relative url() is relative to the sheet, as in UI Toolkit: stored as an absolute project path;
                    // project://database/Assets/... (what UI Builder writes) is one too, without its query and fragment
                    bool projectUrl = v.StartsWith("project://database/".AsSpan(), StringComparison.Ordinal);
                    if (t.Kind == UssTokenKind.Url && v.Length > 0 && (projectUrl
                        || (sheet.Path.Length > 0 && v[0] != '/' && !v.Contains("://".AsSpan(), StringComparison.Ordinal))))
                    {
                        t.Name = UiNames.Intern("/" + UiPaths.Resolve(sheet.Path, v.ToString()));
                    }
                    else
                    {
                        t.Name = UiNames.Intern(v);
                    }
                    sheet.AddToken(t);
                    return true;
                }

                case "var":
                {
                    int a = open + 1;
                    while (a < close && char.IsWhiteSpace(s[a]))
                    {
                        a++;
                    }

                    int ns = a;
                    while (a < close && IsIdentChar(s[a]))
                    {
                        a++;
                    }

                    ReadOnlySpan<char> varName = s.Slice(ns, a - ns);
                    if (!varName.StartsWith("--") || varName.Length < 3)
                    {
                        Error(ns, "var() needs a custom property name (--name)");
                        return false;
                    }

                    while (a < close && char.IsWhiteSpace(s[a]))
                    {
                        a++;
                    }

                    hasVar = true;
                    t.Kind = UssTokenKind.Var;
                    t.Name = UiNames.Intern(varName);
                    t.Fallback = -1;
                    int self = sheet.AddToken(t);
                    if (a < close)
                    {
                        if (s[a] != ',')
                        {
                            Error(a, "expected ',' or ')' in var()");
                            return false;
                        }

                        int before = sheet.TokenTotal;
                        if (!Tokenize(a + 1, close, ref hasVar))
                        {
                            return false;
                        }

                        sheet.Tokens[self].Fallback = sheet.TokenTotal - before;
                    }

                    return true;
                }
            }

            Error(at, "unsupported function " + name.ToString() + "()");
            return false;
        }

        private static bool HexColor(ReadOnlySpan<char> h, out Color4 c)
        {
            c = default;
            if (h.Length is not (3 or 4 or 6 or 8))
            {
                return false;
            }

            Span<int> v = stackalloc int[4];
            v[3] = 255;
            if (h.Length <= 4)
            {
                for (int k = 0; k < h.Length; k++)
                {
                    int d = Hex(h[k]);
                    v[k] = d * 17;
                }
            }
            else
            {
                for (int k = 0; k < h.Length / 2; k++)
                {
                    v[k] = Hex(h[2 * k]) * 16 + Hex(h[2 * k + 1]);
                }
            }

            c = Color4.FromBytes(v[0], v[1], v[2], v[3] / 255f);
            return true;
        }

        private static int Hex(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

        /// <summary>rgb(r, g, b) / rgba(r, g, b, a); components 0..255 or percentages, alpha 0..1 or a percentage; commas or spaces.</summary>
        private static bool RgbColor(ReadOnlySpan<char> args, out Color4 c)
        {
            c = default;
            Span<float> v = stackalloc float[4];
            v[3] = 1;
            int n = 0;
            int i = 0;
            while (i < args.Length)
            {
                while (i < args.Length && (char.IsWhiteSpace(args[i]) || args[i] == ',' || args[i] == '/'))
                {
                    i++;
                }

                if (i >= args.Length)
                {
                    break;
                }

                int st = i;
                while (i < args.Length && !char.IsWhiteSpace(args[i]) && args[i] != ',' && args[i] != '/')
                {
                    i++;
                }

                if (n == 4)
                {
                    return false;
                }

                ReadOnlySpan<char> part = args.Slice(st, i - st);
                bool percent = part.EndsWith("%");
                if (percent)
                {
                    part = part.Slice(0, part.Length - 1);
                }

                if (!float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float x))
                {
                    return false;
                }

                v[n] = n < 3 ? (percent ? x * 2.55f : x) : (percent ? x / 100f : x);
                n++;
            }

            if (n is not (3 or 4))
            {
                return false;
            }

            c = new Color4(Math.Clamp(v[0], 0, 255) / 255f, Math.Clamp(v[1], 0, 255) / 255f, Math.Clamp(v[2], 0, 255) / 255f, Math.Clamp(v[3], 0, 1));
            return true;
        }
    }
}
