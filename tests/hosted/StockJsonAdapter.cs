// Test-only adapter for plain JSON fixtures on CI. The shipped repair hook still uses
// Dressmaker's Framework.dll. Native integration tests cover its distinct wire syntax.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Framework {
    public class JSONValue {
        internal static JSONValue Wrap(object value) {
            if (value == null) return null;
            if (value is int) return new JSONIntValue { IntValue = (int)value };
            if (value is string) return new JSONStringValue { StringValue = (string)value };
            if (value is IDictionary<string,object>) return new JSONObject((IDictionary<string,object>)value);
            if (value is object[]) return new JSONArrayValue { Elements = ((object[])value).Select(Wrap).ToArray() };
            return new JSONValue();
        }
    }

    public sealed class JSONIntValue : JSONValue { public int IntValue; }
    public sealed class JSONStringValue : JSONValue { public string StringValue; }
    public sealed class JSONField { public string Name; public JSONValue JSONValue; }
    public sealed class JSONArrayValue : JSONValue {
        public JSONValue[] Elements;
        public int Length { get { return Elements.Length; } }
    }
    public sealed class JSONObject : JSONValue {
        public JSONField[] Fields;
        public JSONObject(string text)
            : this((IDictionary<string,object>)new JavaScriptSerializer().DeserializeObject(text)) { }
        internal JSONObject(IDictionary<string,object> fields) {
            Fields = fields.Select(pair => new JSONField { Name = pair.Key, JSONValue = Wrap(pair.Value) }).ToArray();
        }
    }
}

internal class HostedCoreCheck {
    static int Main(string[] args) {
        try {
            var available = new HashSet<string>(args.Skip(3), StringComparer.Ordinal);
            List<string> changes;
            string result = LegacyFabricRecovery.Repair(File.ReadAllText(args[0]), available.Contains,
                                                        args[2], out changes);
            File.WriteAllText(args[1], result);
            Console.WriteLine(changes.Count);
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
