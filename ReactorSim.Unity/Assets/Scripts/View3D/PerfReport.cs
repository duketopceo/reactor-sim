using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ReactorSim
{
    /// <summary>A measured number or "unavailable". Unavailable is never zero: a counter that did not report is not a free frame.</summary>
    public struct PerfValue
    {
        public bool Available;
        public double Value;
        public static PerfValue Unavailable { get { return default(PerfValue); } }
        public static PerfValue Of(double v) { return new PerfValue { Available = true, Value = v }; }
    }

    // Pure (no UnityEngine) perf record for one render view: JSON writer and reader. An unavailable counter is JSON null.
    // The reader is a small flat-object parser so the same file builds in Unity (no System.Text.Json there) and in the tests.
    public sealed class PerfReport
    {
        public const int SchemaVersion = 1;

        public int Schema = SchemaVersion;
        public string View = "";
        public int Frames;
        public PerfValue FrameMsP50, FrameMsP95, Batches, SetPassCalls, DrawCalls, Triangles, Vertices;

        private static readonly string[] CounterKeys = { "frame_ms_p50", "frame_ms_p95", "batches", "setpass_calls", "draw_calls", "triangles", "vertices" };

        private PerfValue[] Counters() { return new[] { FrameMsP50, FrameMsP95, Batches, SetPassCalls, DrawCalls, Triangles, Vertices }; }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"schema\": ").Append(Schema.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"view\": ").Append(Quote(View)).Append(",\n");
            sb.Append("  \"frames\": ").Append(Frames.ToString(CultureInfo.InvariantCulture));
            PerfValue[] c = Counters();
            for (int i = 0; i < CounterKeys.Length; i++)
            {
                sb.Append(",\n  \"").Append(CounterKeys[i]).Append("\": ");
                if (!c[i].Available) sb.Append("null");
                else sb.Append(c[i].Value.ToString("R", CultureInfo.InvariantCulture));
            }
            sb.Append("\n}\n");
            return sb.ToString();
        }

        public static PerfReport Parse(string json)
        {
            PerfReport r;
            string error;
            if (!TryParse(json, out r, out error)) throw new FormatException(error);
            return r;
        }

        public static bool TryParse(string json, out PerfReport report, out string error)
        {
            report = null;
            Dictionary<string, object> map;
            if (!ParseFlatObject(json, out map, out error)) return false;

            object schemaObj;
            if (!map.TryGetValue("schema", out schemaObj) || !(schemaObj is double) || (double)schemaObj != SchemaVersion)
            {
                error = "unsupported or missing schema (expected " + SchemaVersion + ")";
                return false;
            }
            var r = new PerfReport { Schema = SchemaVersion };
            object v;
            if (map.TryGetValue("view", out v))
            {
                if (!(v is string)) { error = "view must be a string"; return false; }
                r.View = (string)v;
            }
            if (map.TryGetValue("frames", out v))
            {
                if (!(v is double)) { error = "frames must be a number"; return false; }
                r.Frames = (int)(double)v;
            }
            var values = new PerfValue[CounterKeys.Length];
            for (int i = 0; i < CounterKeys.Length; i++)
            {
                if (!map.TryGetValue(CounterKeys[i], out v) || v == null) continue;   // missing or null: unavailable
                if (!(v is double)) { error = CounterKeys[i] + " must be a number or null"; return false; }
                values[i] = PerfValue.Of((double)v);
            }
            r.FrameMsP50 = values[0]; r.FrameMsP95 = values[1]; r.Batches = values[2]; r.SetPassCalls = values[3];
            r.DrawCalls = values[4]; r.Triangles = values[5]; r.Vertices = values[6];
            report = r;
            error = null;
            return true;
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s ?? "")
            {
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }

        // Values are string, double or null. Nested objects and arrays are rejected.
        private static bool ParseFlatObject(string s, out Dictionary<string, object> map, out string error)
        {
            map = new Dictionary<string, object>();
            error = null;
            if (string.IsNullOrWhiteSpace(s)) { error = "empty input"; return false; }
            int i = 0;
            Skip(s, ref i);
            if (i >= s.Length || s[i] != '{') { error = "expected a JSON object"; return false; }
            i++;
            Skip(s, ref i);
            if (i < s.Length && s[i] == '}') return Trailing(s, i + 1, out error);
            while (true)
            {
                Skip(s, ref i);
                string key;
                if (!ReadString(s, ref i, out key)) { error = "expected a quoted key at " + i; return false; }
                Skip(s, ref i);
                if (i >= s.Length || s[i] != ':') { error = "expected ':' at " + i; return false; }
                i++;
                Skip(s, ref i);
                object val;
                if (!ReadValue(s, ref i, out val)) { error = "bad value for '" + key + "' at " + i; return false; }
                map[key] = val;
                Skip(s, ref i);
                if (i >= s.Length) { error = "unterminated object"; return false; }
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') return Trailing(s, i + 1, out error);
                error = "expected ',' or '}' at " + i;
                return false;
            }
        }

        private static bool Trailing(string s, int i, out string error)
        {
            Skip(s, ref i);
            error = i < s.Length ? "unexpected text after the object" : null;
            return error == null;
        }

        private static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        private static bool ReadValue(string s, ref int i, out object val)
        {
            val = null;
            if (i >= s.Length) return false;
            if (s[i] == '"') { string str; if (!ReadString(s, ref i, out str)) return false; val = str; return true; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return true; }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            double d;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                || double.IsNaN(d) || double.IsInfinity(d)) return false;
            val = d;
            return true;
        }

        private static bool ReadString(string s, ref int i, out string str)
        {
            str = null;
            if (i >= s.Length || s[i] != '"') return false;
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char ch = s[i++];
                if (ch == '"') { str = sb.ToString(); return true; }
                if (ch != '\\') { sb.Append(ch); continue; }
                if (i >= s.Length) return false;
                char e = s[i++];
                switch (e)
                {
                    case '"': case '\\': case '/': sb.Append(e); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'u':
                        int code;
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return false;
                        sb.Append((char)code); i += 4; break;
                    default: return false;
                }
            }
            return false;
        }
    }
}
