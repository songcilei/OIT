using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace PdgWorld.Sop
{
    [Serializable] public sealed class LoopAlias { public string name, beginId; }
    [Serializable] public sealed class FxChannel
    {
        public int channel; // translate XYZ, rotate XYZ, scale XYZ
        public bool enabled;
        public string formula;
        [NonSerialized] string cachedText,error;
        [NonSerialized] internal FxProgram program;
        public string SyntaxError { get { if(program==null && error==null || cachedText!=formula){try{Compile();}catch(FormatException){}}return error; } }
        internal FxProgram Compile()
        {
            if(program==null && error==null || cachedText!=formula)
            {
                program=null; error=null; cachedText=formula;
                try {program=new FxProgram(formula);} catch(FormatException e){error=e.Message;}
            }
            if(error!=null)throw new FormatException(error); return program;
        }
    }
    public sealed partial class SopNode
    {
        public FxChannel[] fx=Array.Empty<FxChannel>();
        public LoopAlias[] aliases=Array.Empty<LoopAlias>();
        internal string ResolveAlias(string name)
        {
            if(name==null)return null;
            if(aliases!=null)foreach(var a in aliases)if(a!=null && a.name==name && !string.IsNullOrEmpty(a.beginId))return a.beginId;
            throw new ArgumentException("Unknown loop alias @"+name+". Insert a Begin reference in fx.");
        }
        public static string ChannelName(int c)=>c<0||c>8?"Invalid FX channel":(c<3?"Translate":c<6?"Rotate":"Scale")+" "+"XYZ"[c%3];
    }
    // Compile a bounded arithmetic grammar into delegates; no scripting engine or reflection.
    internal sealed class FxProgram
    {
        internal delegate float Resolve(string alias,LoopParameter field);
        delegate float Term(Resolve vars);
        readonly Term code;
        public readonly HashSet<string> sources=new HashSet<string>(); // null = innermost
        string text;int at,depth;
        public FxProgram(string input)
        {
            text=input??""; if(text.Length>512)throw Fail("Formula exceeds 512 characters");
            code=Sum(); Space(); if(at!=text.Length)throw Fail("Unexpected character"); text=null;
        }
        public float Eval(Resolve vars)
        {
            float v=code(vars);if(float.IsNaN(v)||float.IsInfinity(v))throw new ArithmeticException("Non-finite result (check division by zero)");return v;
        }
        FormatException Fail(string why)=>new FormatException(why+" at column "+(at+1));
        char Ch=>at<text.Length?text[at]:'\0';
        void Space(){while(char.IsWhiteSpace(Ch))at++;}
        bool Eat(char c){Space();if(Ch!=c)return false;at++;return true;}
        void Need(char c){if(!Eat(c))throw Fail("Expected '"+c+"'");}
        string Word(){Space();int i=at;if(!char.IsLetter(Ch)&&Ch!='_')throw Fail("Expected identifier");while(char.IsLetterOrDigit(Ch)||Ch=='_')at++;return text.Substring(i,at-i);}
        Term Sum(){var a=Product();while(true){if(Eat('+')){var l=a;var r=Product();a=v=>l(v)+r(v);}else if(Eat('-')){var l=a;var r=Product();a=v=>l(v)-r(v);}else return a;}}
        Term Product(){var a=Atom();while(true){Space();char op=Ch;if(op!='*'&&op!='/'&&op!='%')return a;at++;var l=a;var r=Atom();a=v=>{float x=l(v),y=r(v);if(op!='*'&&y==0)throw new ArithmeticException("Division by zero");return op=='*'?x*y:op=='/'?x/y:x%y;};}}
        Term Atom()
        {
            if(++depth>48)throw Fail("Too deeply nested");try {
                if(Eat('-')){var a=Atom();return v=>-a(v);}if(Eat('+'))return Atom();
                if(Eat('(')){var a=Sum();Need(')');return a;}
                if(Eat('@')){string key=null,field=Word();if(Eat('.')){key=field;field=Word();}
                    LoopParameter p=field=="iteration"?LoopParameter.Iteration:field=="count"?LoopParameter.Count:field=="value"?LoopParameter.Value:throw Fail("Unknown variable "+field);
                    sources.Add(key); return v=>v(key,p);}
                if(char.IsDigit(Ch)||Ch=='.') {int i=at;while(char.IsDigit(Ch))at++;if(Ch=='.'){at++;while(char.IsDigit(Ch))at++;}
                    if(Ch=='e'||Ch=='E'){at++;if(Ch=='+'||Ch=='-')at++;while(char.IsDigit(Ch))at++;}
                    if(!float.TryParse(text.Substring(i,at-i),NumberStyles.Float,CultureInfo.InvariantCulture,out float f)||float.IsInfinity(f))throw Fail("Invalid number");return v=>f;}
                var fn=Word();Need('(');var x=Sum();Need(',');var y=Sum();
                if(fn=="min"||fn=="max"){Need(')');return v=>fn=="min"?Mathf.Min(x(v),y(v)):Mathf.Max(x(v),y(v));}
                if(fn!="clamp"&&fn!="lerp")throw Fail("Unknown function "+fn);
                Need(',');var z=Sum();Need(')');return v=>fn=="clamp"?Mathf.Clamp(x(v),y(v),z(v)):Mathf.LerpUnclamped(x(v),y(v),z(v));
            } finally{depth--;}
        }
    }
}
