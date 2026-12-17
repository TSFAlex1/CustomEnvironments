// Event targets. A selector is a list of terms separated by commas; an object is matched when any
// positive term matches it and no "!" term does. A term is atoms joined with "+" (all must match).
//
//   *            every object            #glow          tagged "glow"        type:box   every box
//   pillar       the object "pillar"     pillar[3]      repeat index 3       pillar[2-5] / pillar[4-]
//   pillar[even] / pillar[odd]           #glow+#left    tagged both          #glow,!pillar[0]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CustomEnvironments.Core
{
    public sealed class Selector
    {
        enum AtomKind { All, Tag, Id, Type }

        struct Atom
        {
            public AtomKind Kind;
            public string Name;
            public ShapeType Type;
            public int From, To;          // repeat index range, To = -1 for open ended
            public int Step;              // 2 with Parity (0 = even, 1 = odd), else 1
            public int Parity;
            public bool Indexed;
        }

        sealed class Term { public bool Negate; public readonly List<Atom> Atoms = new List<Atom>(); }

        readonly List<Term> terms = new List<Term>();
        public string Text { get; private set; }

        /// <summary>Returns null and sets error when the text is not a valid selector.</summary>
        public static Selector Parse(string text, out string error)
        {
            error = null;
            var selector = new Selector { Text = text };
            if (string.IsNullOrWhiteSpace(text)) { error = "is empty"; return null; }
            foreach (var rawTerm in SplitTop(text, ','))
            {
                var termText = rawTerm.Trim();
                if (termText.Length == 0) { error = "has an empty part"; return null; }
                var term = new Term();
                if (termText[0] == '!') { term.Negate = true; termText = termText.Substring(1).Trim(); }
                foreach (var rawAtom in SplitTop(termText, '+'))
                {
                    if (!ParseAtom(rawAtom.Trim(), out var atom, out error)) return null;
                    term.Atoms.Add(atom);
                }
                selector.terms.Add(term);
            }
            if (selector.terms.All(t => t.Negate)) { error = "only excludes objects (add a positive term such as *)"; return null; }
            return selector;
        }

        static IEnumerable<string> SplitTop(string text, char separator)
        {
            var depth = 0;
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '[') depth++;
                else if (text[i] == ']') depth--;
                else if (text[i] == separator && depth == 0) { yield return text.Substring(start, i - start); start = i + 1; }
            }
            yield return text.Substring(start);
        }

        static bool ParseAtom(string text, out Atom atom, out string error)
        {
            atom = new Atom { Step = 1, To = -1 };
            error = null;
            if (text.Length == 0) { error = "has an empty part"; return false; }
            if (text == "*") { atom.Kind = AtomKind.All; return true; }
            if (text[0] == '#')
            {
                atom.Kind = AtomKind.Tag; atom.Name = text.Substring(1);
                if (atom.Name.Length == 0) { error = "has a '#' without a tag name"; return false; }
                return true;
            }
            if (text.StartsWith("type:", StringComparison.Ordinal))
            {
                var name = text.Substring(5);
                if (!Enum.TryParse(name, true, out ShapeType type) || char.IsDigit(name.FirstOrDefault()))
                { error = "'" + name + "' is not an object type"; return false; }
                atom.Kind = AtomKind.Type; atom.Type = type;
                return true;
            }

            atom.Kind = AtomKind.Id;
            var bracket = text.IndexOf('[');
            if (bracket < 0) { atom.Name = text; return true; }
            if (!text.EndsWith("]", StringComparison.Ordinal)) { error = "'" + text + "' is missing a ']'"; return false; }
            atom.Name = text.Substring(0, bracket);
            var inside = text.Substring(bracket + 1, text.Length - bracket - 2).Trim();
            atom.Indexed = true;
            if (inside == "*") atom.Indexed = false;
            else if (inside == "even") { atom.Step = 2; atom.Parity = 0; }
            else if (inside == "odd") { atom.Step = 2; atom.Parity = 1; }
            else
            {
                var dash = inside.IndexOf('-');
                if (dash < 0)
                {
                    if (!int.TryParse(inside, NumberStyles.None, CultureInfo.InvariantCulture, out atom.From)) { error = "'" + inside + "' is not an index"; return false; }
                    atom.To = atom.From;
                }
                else
                {
                    var a = inside.Substring(0, dash).Trim();
                    var b = inside.Substring(dash + 1).Trim();
                    if (!int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out atom.From)) { error = "'" + inside + "' is not an index range"; return false; }
                    if (b.Length > 0 && !int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out atom.To)) { error = "'" + inside + "' is not an index range"; return false; }
                    if (atom.To >= 0 && atom.To < atom.From) { error = "the range '" + inside + "' ends before it starts"; return false; }
                }
            }
            if (atom.Name.Length == 0) { error = "'" + text + "' has no object id"; return false; }
            return true;
        }

        static bool Matches(Atom a, SceneNode n)
        {
            switch (a.Kind)
            {
                case AtomKind.All: return true;
                case AtomKind.Tag: return n.Def.Tags.Contains(a.Name);
                case AtomKind.Type: return n.Def.Type == a.Type;
                default:
                    if (n.Def.Id != a.Name) return false;
                    if (!a.Indexed && a.Step == 1) return true;
                    if (a.Step == 2) return n.RepeatIndex % 2 == a.Parity;
                    return n.RepeatIndex >= a.From && (a.To < 0 || n.RepeatIndex <= a.To);
            }
        }

        public bool Matches(SceneNode node)
        {
            var hit = false;
            foreach (var term in terms)
            {
                if (!term.Atoms.All(a => Matches(a, node))) continue;
                if (term.Negate) return false;
                hit = true;
            }
            return hit;
        }

        /// <summary>Ids, tags and types that a positive term names, so the validator can warn about typos.</summary>
        public IEnumerable<string> Unknown(ICollection<string> ids, ICollection<string> tags)
        {
            foreach (var term in terms)
                foreach (var atom in term.Atoms)
                {
                    if (atom.Kind == AtomKind.Id && !ids.Contains(atom.Name)) yield return atom.Name;
                    else if (atom.Kind == AtomKind.Tag && !tags.Contains(atom.Name)) yield return "#" + atom.Name;
                }
        }
    }
}
