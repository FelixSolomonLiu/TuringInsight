// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;

namespace HardwareDashboard.Application.Native;

/// <summary>
/// Read-only managed wrapper over C++20 turing_native's COM IWbemServices JSON bridge.
/// Eliminates the heavy System.Management NuGet dependency while preserving full Windows
/// hardware inventory and OEM thermal-interface discovery.
/// </summary>
internal static class NativeWmiClient
{
    public sealed record WmiRow(IReadOnlyDictionary<string, JsonElement> Properties)
    {
        public string? GetString(string name)
        {
            if (!TryGetProperty(name, out var el)) return null;
            return el.ValueKind switch
            {
                JsonValueKind.String => Normalize(el.GetString()),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => Normalize(el.ToString()),
                _ => null,
            };
        }

        public ulong? GetUInt64(string name)
        {
            if (!TryGetProperty(name, out var el)) return null;
            if (el.ValueKind == JsonValueKind.Number)
            {
                if (el.TryGetUInt64(out var u64)) return u64;
                if (el.TryGetInt64(out var i64) && i64 >= 0) return (ulong)i64;
                if (el.TryGetDouble(out var d) && double.IsFinite(d) && d >= 0) return (ulong)Math.Round(d);
            }
            if (el.ValueKind == JsonValueKind.String &&
                ulong.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return null;
        }

        public double? GetDouble(string name)
        {
            if (!TryGetProperty(name, out var el)) return null;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d) && double.IsFinite(d))
            {
                return d;
            }
            if (el.ValueKind == JsonValueKind.String &&
                double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                double.IsFinite(parsed))
            {
                return parsed;
            }
            return null;
        }

        public bool? GetBoolean(string name)
        {
            if (!TryGetProperty(name, out var el)) return null;
            return el.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when el.TryGetInt32(out var i) => i != 0,
                JsonValueKind.String when bool.TryParse(el.GetString(), out var b) => b,
                _ => null,
            };
        }

        public string[] GetStringArray(string name)
        {
            if (!TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var list = new List<string>();
            foreach (var item in el.EnumerateArray())
            {
                var s = item.ValueKind == JsonValueKind.String ? Normalize(item.GetString()) : Normalize(item.ToString());
                if (s is not null) list.Add(s);
            }
            return list.ToArray();
        }

        public bool TryGetProperty(string name, out JsonElement value)
        {
            if (Properties.TryGetValue(name, out value)) return true;
            foreach (var kv in Properties)
            {
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        private static string? Normalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }

    public static (int Status, List<WmiRow> Rows) Query(string namespacePath, string wql)
    {
        var rc = TuringNativeInterop.QueryWmiJson(namespacePath, wql, out var json);
        if (rc != TiNativeConstants.Ok || string.IsNullOrWhiteSpace(json))
        {
            return (rc, []);
        }

        var rows = new List<WmiRow>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return (TiNativeConstants.ErrInternal, []);
        }

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;
            var dict = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in element.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Clone();
            }
            rows.Add(new WmiRow(dict));
        }

        return (TiNativeConstants.Ok, rows);
    }

    public static bool ClassExists(string namespacePath, string className) =>
        TuringNativeInterop.WmiClassExists(namespacePath, className, out var exists) == TiNativeConstants.Ok && exists;
}
