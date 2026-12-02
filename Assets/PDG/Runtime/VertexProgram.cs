using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace PdgWorld
{
    // Compiled closures address bound columns, never reflection or dynamic code generation.
    public sealed class VertexProgram
    {
        delegate Vector3 Eval(int i, Vector3[][] columns);
        sealed class Instruction
        {
            public int dst, axis;
            public Eval rhs;
        }

        readonly List<Instruction> ops = new List<Instruction>();
        readonly List<string> names = new List<string>
        {
            "P",
            "N",
            "Cd",
            "uv"
        };
        readonly HashSet<string> defined = new HashSet<string>
        {
            "P",
            "N",
            "Cd",
            "uv"
        };
        string[] tokens;
        int at;
        string Peek => at < tokens.Length ? tokens[at] : "";

        string Take()
        {
            if (Peek == "")
                throw new FormatException("Unexpected end");
            return tokens[at++];
        }

        bool Eat(string t)
        {
            if (Peek != t)
                return false;
            at++;
            return true;
        }

        void Need(string t)
        {
            if (!Eat(t))
                throw new FormatException("Expected " + t + ", found " + Peek);
        }

        public VertexProgram(string source)
        {
            if (source == null || source.Length > 4096)
                throw new FormatException("Wrangle size limit");
            tokens = Regex.Matches(source, @"\s+|@[a-zA-Z_]\w*|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?|[a-zA-Z_]\w*|>=|<=|==|!=|.").Cast<Match>().Select(m => m.Value).Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
            if (tokens.Length > 512)
                throw new FormatException("Wrangle token limit (512)");
            while (Peek != "")
            {
                string name = Name();
                int d = Slot(name), axis = Axis();
                Need("=");
                var rhs = Expr();
                ops.Add(new Instruction { dst = d, axis = axis, rhs = rhs });
                defined.Add(name);
                if (Peek != "")
                    Need(";");
            }

            if (names.Count > 20)
                throw new FormatException("Max 16 named columns");
        }

        string Name()
        {
            var t = Take();
            if (t[0] != '@')
                throw new FormatException("Expected @attribute");
            return t.Substring(1);
        }

        int Slot(string n)
        {
            int ix = names.IndexOf(n);
            if (ix >= 0)
                return ix;
            names.Add(n);
            return names.Count - 1;
        }

        int Axis()
        {
            if (!Eat("."))
                return -1;
            var t = Take();
            int a = t == "x" ? 0 : t == "y" ? 1 : t == "z" ? 2 : -1;
            if (a < 0)
                throw new FormatException("Expected x/y/z");
            return a;
        }

        static int Prec(string op)
        {
            switch (op)
            {
                case "==":
                case "!=":
                case ">":
                case "<":
                case ">=":
                case "<=":
                    return 1;
                case "+":
                case "-":
                    return 2;
                case "*":
                case "/":
                    return 3;
                default:
                    return 0;
            }
        }

        Eval Expr(int level = 1)
        {
            var a = Atom();
            while (Prec(Peek) >= level)
            {
                var op = Take();
                var left = a;
                var b = Expr(Prec(op) + 1);
                a = (i, c) => Calc(left(i, c), b(i, c), op);
            }

            return a;
        }

        static Vector3 Calc(Vector3 a, Vector3 b, string op)
        {
            switch (op)
            {
                case "+":
                    return a + b;
                case "-":
                    return a - b;
                case "*":
                    return Vector3.Scale(a, b);
                case "/":
                    return new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);
                default:
                    return Vector3.one * ((op == ">" ? a.x > b.x : op == "<" ? a.x < b.x : op == ">=" ? a.x >= b.x : op == "<=" ? a.x <= b.x : op == "==" ? a.x == b.x : a.x != b.x) ? 1 : 0);
            }
        }

        Eval Atom()
        {
            if (Eat("-"))
            {
                var v = Atom();
                return (i, c) => -v(i, c);
            }

            if (Eat("("))
            {
                var v = Expr();
                Need(")");
                return v;
            }

            if (Peek.StartsWith("@"))
            {
                int s = Slot(Name()), axis = Axis();
                return (i, c) => axis < 0 ? c[s][i] : Vector3.one * c[s][i][axis];
            }

            var t = Take();
            if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                return (i, c) => Vector3.one * f;
            Need("(");
            var a = Expr();
            Need(",");
            var b = Expr();
            Need(",");
            var d = Expr();
            Need(")");
            if (t == "vec")
                return (i, c) => new Vector3(a(i, c).x, b(i, c).x, d(i, c).x);
            if (t == "select")
                return (i, c) => a(i, c).x != 0 ? b(i, c) : d(i, c);
            throw new FormatException("Unknown function " + t);
        }

        public Surface Run(Surface input)
        {
            var s = input.Copy();
            int n = s.P.Length;
            var uv = new Vector3[n];
            for (int i = 0; i < n; i++)
                uv[i] = s.uv[i];
            var c = new Vector3[names.Count][];
            c[0] = s.P;
            c[1] = s.N;
            c[2] = s.Cd;
            c[3] = uv;
            for (int j = 4; j < c.Length; j++)
                if (!s.attributes.TryGetValue(names[j], out c[j]))
                {
                    if (!defined.Contains(names[j]))
                        throw new ArgumentException("Missing @" + names[j]);
                    s.attributes[names[j]] = c[j] = new Vector3[n];
                }

            foreach (var op in ops)
                for (int i = 0; i < n; i++)
                {
                    var v = op.rhs(i, c);
                    if (op.axis < 0)
                        c[op.dst][i] = v;
                    else
                        c[op.dst][i][op.axis] = v.x;
                }

            for (int i = 0; i < n; i++)
                s.uv[i] = uv[i];
            s.Validate();
            return s;
        }
    }
}
