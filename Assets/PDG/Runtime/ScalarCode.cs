using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PdgWorld
{
    // Tiny typed scalar assignment language. Compile once per graph; no parsing or allocation per element.
    public sealed class ScalarCode
    {
        public struct Row
        {
            public float x, y, z, u, v, density, road, corner;
        }

        enum I
        {
            Lit,
            X,
            Y,
            Z,
            U,
            V,
            D,
            R,
            C,
            Add,
            Sub,
            Mul,
            Div,
            Neg,
            Sin,
            Cos,
            Abs,
            Min,
            Max,
            Sat
        }

        readonly List<(I op, float n)> ops = new List<(I, float)>();
        readonly string dest;
        ScalarCode(string target)
        {
            dest = target;
        }

        public static ScalarCode Compile(string source, Op domain)
        {
            if (string.IsNullOrWhiteSpace(source) || source.Length > 512)
                throw new FormatException("Expression must be 1..512 characters");
            string[] sides = source.Trim().TrimEnd(';').Split('=');
            if (sides.Length != 2)
                throw new FormatException("Expected one assignment");
            string lhs = sides[0].Trim();
            if (!(domain == Op.PointWrangle && lhs == "@P.y" || domain == Op.VertexWrangle && (lhs == "@uv.x" || lhs == "@uv.y") || domain == Op.DensityWrangle && lhs == "@density"))
                throw new FormatException("Invalid write target: " + lhs);
            var code = new ScalarCode(lhs);
            var tokens = new List<string>();
            foreach (Match m in Regex.Matches(sides[1], @"\s+|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?|@?[A-Za-z_][\w.]*|."))
                if (!string.IsNullOrWhiteSpace(m.Value))
                    tokens.Add(m.Value);
            int k = 0;
            string Peek() => k < tokens.Count ? tokens[k] : "";
            void Need(string t)
            {
                if (Peek() != t)
                    throw new FormatException("Expected '" + t + "' at token " + k);
                k++;
            }

            void Emit(I i) => code.ops.Add((i, 0));
            void Atom()
            {
                string t = Peek();
                if (t == "")
                    throw new FormatException("Missing operand");
                k++;
                if (t == "-")
                {
                    Atom();
                    Emit(I.Neg);
                    return;
                }

                if (t == "(")
                {
                    Expr(0);
                    Need(")");
                    return;
                }

                if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out float n))
                {
                    if (float.IsInfinity(n) || float.IsNaN(n))
                        throw new FormatException("Non-finite literal");
                    code.ops.Add((I.Lit, n));
                    return;
                }

                switch (t)
                {
                    case "@P.x":
                        Emit(I.X);
                        return;
                    case "@P.y":
                        Emit(I.Y);
                        return;
                    case "@P.z":
                        Emit(I.Z);
                        return;
                    case "@uv.x":
                        if (domain == Op.VertexWrangle)
                        {
                            Emit(I.U);
                            return;
                        }

                        break;
                    case "@uv.y":
                        if (domain == Op.VertexWrangle)
                        {
                            Emit(I.V);
                            return;
                        }

                        break;
                    case "@corner":
                        if (domain == Op.VertexWrangle)
                        {
                            Emit(I.C);
                            return;
                        }

                        break;
                    case "@density":
                        if (domain == Op.DensityWrangle)
                        {
                            Emit(I.D);
                            return;
                        }

                        break;
                    case "@roadDistance":
                        if (domain == Op.DensityWrangle)
                        {
                            Emit(I.R);
                            return;
                        }

                        break;
                    case "sin":
                    case "cos":
                    case "abs":
                    case "min":
                    case "max":
                    case "saturate":
                        Need("(");
                        Expr(0);
                        if (t == "min" || t == "max")
                        {
                            Need(",");
                            Expr(0);
                        }

                        Need(")");
                        Emit(t == "sin" ? I.Sin : t == "cos" ? I.Cos : t == "abs" ? I.Abs : t == "min" ? I.Min : t == "max" ? I.Max : I.Sat);
                        return;
                }

                throw new FormatException("Unknown or unavailable field/function: " + t);
            }

            void Expr(int prec)
            {
                Atom();
                while (true)
                {
                    string t = Peek();
                    int p = t == "+" || t == "-" ? 1 : t == "*" || t == "/" ? 2 : -1;
                    if (p < prec)
                        return;
                    k++;
                    Expr(p + 1);
                    Emit(t == "+" ? I.Add : t == "-" ? I.Sub : t == "*" ? I.Mul : I.Div);
                }
            }

            Expr(0);
            if (k != tokens.Count || code.ops.Count > 64)
                throw new FormatException("Unexpected token or expression exceeds 64 instructions");
            return code;
        }

        public void Run(ref Row r, float[] stack)
        {
            int i = 0;
            foreach (var a in ops)
            {
                switch (a.op)
                {
                    case I.Add:
                        stack[i - 2] += stack[i - 1];
                        i--;
                        break;
                    case I.Sub:
                        stack[i - 2] -= stack[i - 1];
                        i--;
                        break;
                    case I.Mul:
                        stack[i - 2] *= stack[i - 1];
                        i--;
                        break;
                    case I.Div:
                        float b = stack[--i];
                        stack[i - 1] = b == 0 ? 0 : stack[i - 1] / b;
                        break;
                    case I.Neg:
                        stack[i - 1] = -stack[i - 1];
                        break;
                    case I.Sin:
                        stack[i - 1] = (float)Math.Sin(stack[i - 1]);
                        break;
                    case I.Cos:
                        stack[i - 1] = (float)Math.Cos(stack[i - 1]);
                        break;
                    case I.Abs:
                        stack[i - 1] = Math.Abs(stack[i - 1]);
                        break;
                    case I.Sat:
                        stack[i - 1] = Math.Min(1, Math.Max(0, stack[i - 1]));
                        break;
                    case I.Min:
                        stack[i - 2] = Math.Min(stack[i - 2], stack[i - 1]);
                        i--;
                        break;
                    case I.Max:
                        stack[i - 2] = Math.Max(stack[i - 2], stack[i - 1]);
                        i--;
                        break;
                    default:
                        stack[i++] = a.op == I.Lit ? a.n : a.op == I.X ? r.x : a.op == I.Y ? r.y : a.op == I.Z ? r.z : a.op == I.U ? r.u : a.op == I.V ? r.v : a.op == I.R ? r.road : a.op == I.C ? r.corner : r.density;
                        break;
                }
            }

            float v = stack[0];
            if (float.IsNaN(v) || float.IsInfinity(v))
                throw new ArithmeticException("Non-finite Wrangle output");
            if (dest == "@P.y")
                r.y = v;
            else if (dest == "@uv.x")
                r.u = v;
            else if (dest == "@uv.y")
                r.v = v;
            else
                r.density = v;
        }
    }
}
