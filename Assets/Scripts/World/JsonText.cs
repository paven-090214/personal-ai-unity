using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PersonalAI.World
{
    // Writes text, numbers, places, lists and dictionaries with text keys as JSON. Unity's own JsonUtility cannot leave a field out or
    // write null.
    internal static class JsonText
    {
        public static string Write(object value)
        {
            var text = new StringBuilder();
            Add(text, value);
            return text.ToString();
        }

        private static void Add(StringBuilder text, object value)
        {
            switch (value)
            {
                case null: text.Append("null"); break;
                case string words: Quote(text, words); break;
                case bool yes: text.Append(yes ? "true" : "false"); break;
                case int whole: text.Append(whole.ToString(CultureInfo.InvariantCulture)); break;
                // To the centimetre. Neither infinity nor "not a number" exists in JSON.
                case float number: text.Append(float.IsNaN(number) || float.IsInfinity(number) ? "null" : Math.Round((decimal)number, 2).ToString(CultureInfo.InvariantCulture)); break;
                case Vector3 place: Add(text, new[] { place.x, place.y, place.z }); break;
                case IDictionary<string, object> fields:
                    text.Append('{');
                    bool later = false;
                    foreach (var field in fields)
                    {
                        if (later) text.Append(',');
                        later = true;
                        Quote(text, field.Key);
                        text.Append(':');
                        Add(text, field.Value);
                    }
                    text.Append('}');
                    break;
                case IEnumerable items:
                    text.Append('[');
                    bool next = false;
                    foreach (var item in items)
                    {
                        if (next) text.Append(',');
                        next = true;
                        Add(text, item);
                    }
                    text.Append(']');
                    break;
                default: throw new ArgumentException($"{value.GetType()} cannot be written as JSON.");
            }
        }

        private static void Quote(StringBuilder text, string words)
        {
            text.Append('"');
            foreach (char letter in words)
                if (letter == '"' || letter == '\\') text.Append('\\').Append(letter);
                else if (letter < ' ') text.Append("\\u").Append(((int)letter).ToString("x4"));
                else text.Append(letter);
            text.Append('"');
        }
    }
}
