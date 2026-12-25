using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CustomWorlds
{
    /// <summary>
    /// A small JSON reader. Unity's JsonUtility can't be used in a mod: it leaves out, without any error, every field whose type
    /// is a class from an assembly that wasn't there when the game was built. Here a missing or wrong value throws and names itself.
    /// </summary>
    public sealed class JsonValue
    {
        private readonly object _value;  // null, bool, double, string, List or Dictionary.
        private readonly string _path;

        private JsonValue(object value, string path) { _value = value; _path = path; }

        public static JsonValue Parse(string text)
        {
            var p = new Parser(text);
            return new JsonValue(p.Document(), "");
        }

        private T As<T>(string kind) => _value is T v ? v : throw new InvalidDataException($"{(_path == "" ? "the file" : _path)} should be {kind}");

        public JsonValue this[string key]
        {
            get
            {
                var path = _path == "" ? key : _path + "." + key;
                return As<Dictionary<string, object>>("an object").TryGetValue(key, out var v) ? new JsonValue(v, path)
                    : throw new InvalidDataException($"{path} is missing");
            }
        }

        public bool Has(string key) => As<Dictionary<string, object>>("an object").TryGetValue(key, out var v) && v != null;
        public string Text => As<string>("text");
        public bool Bool => As<bool>("true or false");
        public float Float => (float)As<double>("a number");
        public int Int
        {
            get
            {
                var d = As<double>("a whole number");
                return d == Math.Floor(d) && Math.Abs(d) <= int.MaxValue ? (int)d : throw new InvalidDataException($"{_path} should be a whole number");
            }
        }

        public JsonValue[] Items
        {
            get
            {
                var list = As<List<object>>("a list");
                var items = new JsonValue[list.Count];
                for (var i = 0; i < items.Length; i++) items[i] = new JsonValue(list[i], $"{_path}[{i}]");
                return items;
            }
        }

        public float[] Floats(int count)
        {
            var numbers = Array.ConvertAll(Items, i => i.Float);
            return numbers.Length == count ? numbers : throw new InvalidDataException($"{_path} should have {count} numbers");
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;
            private int _depth;

            public Parser(string s) { _s = s; }

            public object Document()
            {
                var v = Value();
                Space();
                return _i == _s.Length ? v : throw Bad();
            }

            private Exception Bad() => new InvalidDataException($"not valid JSON at character {_i}");
            private void Space() { while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\n' || _s[_i] == '\r' || _s[_i] == '\t' || _s[_i] == '\uFEFF')) _i++; }
            private char Next() { Space(); return _i < _s.Length ? _s[_i] : throw Bad(); }
            private bool Take(char c) { if (Next() != c) return false; _i++; return true; }
            private object Word(string word, object value)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Bad();
                _i += word.Length;
                return value;
            }

            private object Value()
            {
                if (++_depth > 64) throw Bad();
                try
                {
                    switch (Next())
                    {
                        case '{':
                            _i++;
                            var map = new Dictionary<string, object>();
                            if (Take('}')) return map;
                            do { Space(); var key = String(); if (!Take(':')) throw Bad(); map[key] = Value(); } while (Take(','));
                            return Take('}') ? map : throw Bad();
                        case '[':
                            _i++;
                            var list = new List<object>();
                            if (Take(']')) return list;
                            do list.Add(Value()); while (Take(','));
                            return Take(']') ? list : throw Bad();
                        case '"': return String();
                        case 't': return Word("true", true);
                        case 'f': return Word("false", false);
                        case 'n': return Word("null", null);
                        default:
                            var from = _i;
                            while (_i < _s.Length && "+-.0123456789eE".IndexOf(_s[_i]) >= 0) _i++;
                            return double.TryParse(_s.Substring(from, _i - from), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw Bad();
                    }
                }
                finally { _depth--; }
            }

            private string String()
            {
                if (_i >= _s.Length || _s[_i++] != '"') throw Bad();
                var text = new StringBuilder();
                while (_i < _s.Length)
                {
                    var c = _s[_i++];
                    if (c == '"') return text.ToString();
                    if (c != '\\') { text.Append(c); continue; }
                    if (_i >= _s.Length) break;
                    c = _s[_i++];
                    var at = "\"\\/bfnrt".IndexOf(c);
                    if (at >= 0) text.Append("\"\\/\b\f\n\r\t"[at]);
                    else if (c == 'u' && _i + 4 <= _s.Length && ushort.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u)) { text.Append((char)u); _i += 4; }
                    else throw Bad();
                }
                throw Bad();
            }
        }
    }
}
