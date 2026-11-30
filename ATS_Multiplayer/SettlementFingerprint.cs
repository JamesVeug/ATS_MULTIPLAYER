using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using ATS_Multiplayer.Services;
using Eremite.Controller;
using Eremite.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// R-01: what a settlement holds, to compare two games. Each top-level part of the settlement's state (the game's
/// <c>GameState</c>, what its Save.save holds) as a count and a hash of the part as the game would save it; buildings
/// and actors also one by one, by id. Two games that show the same settlement give the same hashes; the harness's
/// <c>mp_compare</c> (scripts/dev.sh) lists the parts that differ.
/// </summary>
internal static class SettlementFingerprint
{
    /// <summary>Parts that are each player's own, never compared: where the camera looks.</summary>
    public static readonly string[] OwnParts = { "camera" };

    private static readonly FieldInfo[] Parts = typeof(Eremite.Model.State.GameState).GetFields(BindingFlags.Public | BindingFlags.Instance);

    /// <summary>Null when this game is in no settlement.</summary>
    public static Dictionary<string, object> Take(bool detail)
    {
        string key = SettlementSyncService.SettlementKey();
        if (key == null)
        {
            return null;
        }

        Eremite.Model.State.GameState state = GameController.Instance.GameServices.StateService.State;
        Dictionary<string, object> parts = new Dictionary<string, object>();
        List<string> hashes = new List<string>();
        foreach (FieldInfo field in Parts)
        {
            object value = field.GetValue(state);
            string hash = Hash(value);
            parts[field.Name] = new Dictionary<string, object>
            {
                ["count"] = Count(value),
                ["hash"] = hash,
            };
            if (!OwnParts.Contains(field.Name))
            {
                hashes.Add(field.Name + "=" + hash);
            }
        }

        Dictionary<string, object> result = new Dictionary<string, object>
        {
            ["settlement"] = key,
            ["hash"] = Hash(string.Join(";", hashes)),
            ["time"] = Math.Round(state.engine.time, 2),
            ["unscaledTime"] = Math.Round(state.engine.unscaledTime, 2),
            ["lastId"] = state.engine.lastId,
            ["year"] = state.gameplay.year,
            ["paused"] = GameController.Instance.GameServices.TimeScaleService?.IsPaused(),
            ["parts"] = parts,
        };

        if (detail)
        {
            result["buildings"] = ById(state.buildings);
            result["actors"] = ById(state.actors);
        }

        return result;
    }

    /// <summary>One part as the game would save it, or one building or actor of it by id ("villagers:200"): to see why two games differ.</summary>
    public static string Dump(string part, string id)
    {
        if (SettlementSyncService.SettlementKey() == null)
        {
            return null;
        }

        Eremite.Model.State.GameState state = GameController.Instance.GameServices.StateService.State;
        FieldInfo field = Parts.FirstOrDefault(f => f.Name == part) ?? throw new ArgumentException($"part: one of {string.Join(", ", Parts.Select(f => f.Name))}");
        object value = field.GetValue(state);
        if (id != null)
        {
            string[] split = id.Split(':');
            IList list = split.Length == 2 ? value.GetType().GetField(split[0], BindingFlags.Public | BindingFlags.Instance)?.GetValue(value) as IList : null;
            value = list?.Cast<object>().FirstOrDefault(o => o?.GetType().GetField("id", BindingFlags.Public | BindingFlags.Instance)?.GetValue(o)?.ToString() == split[1])
                    ?? throw new ArgumentException($"no {id} in {part}");
        }

        return System.Text.Encoding.UTF8.GetString(WorldSyncService.Serialize(value));
    }

    /// <summary>Every object with an <c>id</c> in the part's lists, by id: its hash.</summary>
    private static Dictionary<string, string> ById(object part)
    {
        Dictionary<string, string> byId = new Dictionary<string, string>();
        foreach (FieldInfo field in part.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.GetValue(part) is not IList list)
            {
                continue;
            }

            foreach (object item in list)
            {
                FieldInfo id = item?.GetType().GetField("id", BindingFlags.Public | BindingFlags.Instance);
                if (id == null)
                {
                    continue;
                }

                byId[$"{field.Name}:{id.GetValue(item)}"] = Hash(item);
            }
        }

        return byId;
    }

    /// <summary>The number of things a part holds: its list's items, or the items of all its list fields.</summary>
    private static int Count(object value)
    {
        switch (value)
        {
            case null:
                return 0;
            case string:
                return 1;
            case ICollection collection:
                return collection.Count;
        }

        int count = 0;
        foreach (FieldInfo field in value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.GetValue(value) is IList list)
            {
                count += list.Count;
            }
        }

        return count;
    }

    /// <summary>The part as the game would save it (its JSON), hashed.</summary>
    private static string Hash(object value)
    {
        string text = value as string ?? Normalised(value);
        using SHA256 sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text)), 0, 8).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>Fields that are each game's own, left out of the hash: the real time since the settlement started.</summary>
    private static readonly string[] OwnFields = { "unscaledTime" };

    private static readonly string[] VectorComputed = { "normalized", "magnitude", "sqrMagnitude", "eulerAngles" };

    private static readonly JsonSerializer Serializer = new JsonSerializer { ReferenceLoopHandling = ReferenceLoopHandling.Ignore };

    /// <summary>
    /// The value's JSON with every number rounded to 3 decimals and every dictionary in the order of its keys: the game writes Unity's vectors and rotations back from
    /// the objects' transforms, whose last float digits differ between two games for the same value (a villager's rotation,
    /// 3.42883482e-08 on one and 3.42883446e-08 on the other). A real difference below a thousandth would go unseen.
    /// </summary>
    private static string Normalised(object value)
    {
        JToken token = value == null ? JValue.CreateNull() : JToken.FromObject(value, Serializer);
        Round(token);
        return token.ToString(Formatting.None);
    }

    private static void Round(JToken token)
    {
        switch (token)
        {
            case JObject obj:
                foreach (string own in OwnFields)
                {
                    obj.Remove(own);
                }

                // A Unity vector's or rotation's computed members, which the serializer writes or leaves out (as a loop)
                // depending on the last bit of a float: the value itself is compared
                if (obj.ContainsKey("x") && obj.ContainsKey("y"))
                {
                    foreach (string computed in VectorComputed)
                    {
                        obj.Remove(computed);
                    }
                }

                // A dictionary's keys in order: two games add the same key to the same dictionary in different slots
                List<JProperty> properties = obj.Properties().OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
                obj.RemoveAll();
                foreach (JProperty property in properties)
                {
                    Round(property.Value);
                    obj.Add(property);
                }

                break;
            case JArray array:
                foreach (JToken item in array)
                {
                    Round(item);
                }

                // A dictionary written as the game saves it, a list of keys and values: in the order of its keys
                if (array.Count > 1 && array.All(i => i is JObject { Count: 2 } pair && pair["Key"] != null && pair.ContainsKey("Value")))
                {
                    List<JToken> pairs = array.OrderBy(i => i["Key"].ToString(Formatting.None), StringComparer.Ordinal).ToList();
                    array.RemoveAll();
                    foreach (JToken pair in pairs)
                    {
                        array.Add(pair);
                    }
                }

                break;
            case JValue { Type: JTokenType.Float } number:
                double rounded = Math.Round(number.Value<double>(), 3);
                number.Value = rounded == 0d ? 0d : rounded; // no "-0"
                break;
        }
    }
}
