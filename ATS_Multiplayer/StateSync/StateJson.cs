using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// R-04: a part of a settlement's state as JSON, the change between two such JSONs, and a change written into the live
/// state objects. The guest's services and views hold references to those very objects (docs/SETTLEMENT-SYNC.md), so a
/// change is written into them in place: an object's fields one by one, a dictionary by key, a list of things with an
/// <c>id</c> by id. Only what cannot be written in place (a number, a string, a list of numbers) is replaced.
/// <para>A change is a JSON object: <c>{"=": value}</c> replaces the value; <c>{"~": {member: change}, "-": [member]}</c>
/// changes an object's members or a dictionary's keys and removes keys; for a list of things with ids <c>"~"</c> and
/// <c>"-"</c> go by id and <c>"o"</c> gives the new order of the ids when it changed; a glade, which has no id, goes by
/// its first field. Another list of objects that kept its length changes item by item: <c>{"i": {index: change}}</c>.</para>
/// </summary>
internal static class StateJson
{
    public const string Set = "=";
    public const string Members = "~";
    public const string Removed = "-";
    public const string Order = "o";
    public const string Items = "i";

    /// <summary>
    /// The game's serializer settings, but dictionaries written as JSON objects keyed by their keys (the game's own
    /// converter writes them as lists of pairs), so a change to one entry is found, and written, by its key.
    /// </summary>
    public static readonly JsonSerializer Serializer = new JsonSerializer
    {
        ContractResolver = new KeyedResolver(),
        ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
    };

    /// <summary>
    /// Members that are each player's own, never sent, written or checked: an order's <c>seen</c> is set by the views as
    /// the player looks at it (the orders button's "new" mark and the new orders alert read it), so a guest keeps its own
    /// and a new order comes to it unseen.
    /// </summary>
    private static readonly HashSet<(Type, string)> PlayersOwn = new()
    {
        (typeof(Eremite.Model.Orders.OrderState), nameof(Eremite.Model.Orders.OrderState.seen)),
    };

    private sealed class KeyedResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            JsonProperty property = base.CreateProperty(member, memberSerialization);
            if (property.PropertyType != null && typeof(IDictionary).IsAssignableFrom(property.PropertyType))
            {
                property.Converter = null;
            }

            if (member.DeclaringType != null && PlayersOwn.Contains((member.DeclaringType, member.Name)))
            {
                property.Ignored = true;
            }

            return property;
        }
    }

    public static JToken ToToken(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value, Serializer);

    public static JObject Whole(JToken value) => new JObject { [Set] = value };

    // ---- the change between two JSONs ----

    /// <summary>The change that turns <paramref name="before"/> into <paramref name="after"/>, or null when they are equal.</summary>
    public static JToken Diff(JToken before, JToken after)
    {
        if (before != null && JToken.DeepEquals(before, after))
        {
            return null;
        }

        if (before is JObject a && after is JObject b)
        {
            JObject members = new JObject();
            JArray removed = new JArray();
            foreach (JProperty property in b.Properties())
            {
                if (!a.TryGetValue(property.Name, out JToken old))
                {
                    members[property.Name] = Whole(property.Value.DeepClone());
                }
                else if (Diff(old, property.Value) is { } change)
                {
                    members[property.Name] = change;
                }
            }

            foreach (JProperty property in a.Properties())
            {
                if (!b.ContainsKey(property.Name))
                {
                    removed.Add(property.Name);
                }
            }

            return Node(members, removed, null);
        }

        if (before is JArray listA && after is JArray listB && Keyed(listA) && Keyed(listB))
        {
            Dictionary<string, JToken> old = listA.ToDictionary(Id);
            JObject members = new JObject();
            JArray removed = new JArray();
            List<string> now = new List<string>();
            foreach (JToken item in listB)
            {
                string id = Id(item);
                now.Add(id);
                if (!old.TryGetValue(id, out JToken was))
                {
                    members[id] = Whole(item.DeepClone());
                }
                else if (Diff(was, item) is { } change)
                {
                    members[id] = change;
                }
            }

            HashSet<string> kept = new HashSet<string>(now);
            foreach (string id in old.Keys.Where(id => !kept.Contains(id)))
            {
                removed.Add(id);
            }

            // The order the guest's list ends in without one: the old items left in their order, the new ones after them
            List<string> expected = listA.Select(Id).Where(kept.Contains).Concat(now.Where(id => !old.ContainsKey(id))).ToList();
            JArray order = expected.SequenceEqual(now) ? null : new JArray(now);
            return Node(members, removed, order);
        }

        // Objects in a list that kept its length (the glades' lists...): item by item
        if (before is JArray itemsA && after is JArray itemsB && itemsA.Count == itemsB.Count && itemsB.Count > 0 && itemsB.All(t => t is JObject or JArray))
        {
            JObject items = new JObject();
            for (int i = 0; i < itemsB.Count; i++)
            {
                if (Diff(itemsA[i], itemsB[i]) is { } change)
                {
                    items[i.ToString(CultureInfo.InvariantCulture)] = change;
                }
            }

            return items.Count > 0 ? new JObject { [Items] = items } : null;
        }

        return Whole(after.DeepClone());
    }

    private static JToken Node(JObject members, JArray removed, JArray order)
    {
        JObject node = new JObject();
        if (members.Count > 0)
        {
            node[Members] = members;
        }

        if (removed.Count > 0)
        {
            node[Removed] = removed;
        }

        if (order != null)
        {
            node[Order] = order;
        }

        return node.Count > 0 ? node : null;
    }

    /// <summary>A list whose items are all objects with an id of their own (the game's buildings, villagers...).</summary>
    private static bool Keyed(JArray list)
    {
        if (list.Count == 0)
        {
            return false;
        }

        HashSet<string> ids = new HashSet<string>();
        foreach (JToken item in list)
        {
            if (Id(item) is not { } id || !ids.Add(id))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A thing's key in a list: its id, or for a glade (which has none) its first field.</summary>
    internal static string Id(JToken item)
    {
        if (item is not JObject obj)
        {
            return null;
        }

        if (obj["id"] is JValue { Type: not JTokenType.Null } id)
        {
            return Convert.ToString(id.Value, CultureInfo.InvariantCulture);
        }

        return obj["fields"] is JArray { Count: > 0 } fields ? "f:" + fields[0].ToString(Formatting.None) : null;
    }

    /// <summary>The same key of a live object (<see cref="Id(JToken)"/>).</summary>
    internal static string IdOf(object item)
    {
        JsonObjectContract contract = item == null ? null : ObjectContract(item.GetType());
        if (contract == null)
        {
            return null;
        }

        JsonProperty id = contract.Properties.GetClosestMatchProperty("id");
        if (id != null && !id.Ignored && id.Readable)
        {
            return Convert.ToString(id.ValueProvider.GetValue(item), CultureInfo.InvariantCulture);
        }

        JsonProperty fields = contract.Properties.GetClosestMatchProperty("fields");
        return fields != null && !fields.Ignored && fields.ValueProvider.GetValue(item) is IList { Count: > 0 } list ? "f:" + ToToken(list[0]).ToString(Formatting.None) : null;
    }

    internal static bool HasKey(Type element)
    {
        JsonObjectContract contract = ObjectContract(element);
        return contract != null && (contract.Properties.GetClosestMatchProperty("id") != null || contract.Properties.GetClosestMatchProperty("fields") != null);
    }

    // ---- a change written into the live objects ----

    /// <summary>
    /// Writes a change into <paramref name="current"/> (of type <paramref name="type"/>) in place where it can, and returns
    /// the value the owner must hold afterwards: the same object, or a new value where it could not be changed in place
    /// (the owner sets it then, and always for a value type).
    /// </summary>
    public static object Apply(object current, Type type, JToken change)
    {
        if (change is not JObject node)
        {
            throw new FormatException($"a change to {type.Name} is not an object: {change}");
        }

        if (node.TryGetValue(Set, out JToken whole))
        {
            return Replace(current, type, whole);
        }

        if (current == null)
        {
            throw new InvalidOperationException($"a change to a {type.Name} this game does not have");
        }

        if (IsStack(current))
        {
            return ApplyToStack(current, node);
        }

        if (node[Items] is JObject items && current is IList indexed)
        {
            Type element = current is Array array ? array.GetType().GetElementType() : ListElement(current.GetType());
            foreach (JProperty item in items.Properties())
            {
                int i = int.Parse(item.Name, CultureInfo.InvariantCulture);
                if (i < 0 || i >= indexed.Count)
                {
                    throw new InvalidOperationException($"a change to item {i} of a list of {indexed.Count}");
                }

                object before = indexed[i];
                object after = Apply(before, element, item.Value);
                if (!ReferenceEquals(before, after) || element.IsValueType)
                {
                    indexed[i] = after;
                }
            }

            return current;
        }

        switch (current)
        {
            case IDictionary dictionary:
                ApplyToDictionary(dictionary, node);
                return current;
            case Array:
                throw new InvalidOperationException($"a change by member to an array ({type.Name})");
            case IList list:
                ApplyToKeyedList(list, node);
                return current;
        }

        if (node[Members] is JObject members)
        {
            JsonObjectContract contract = ObjectContract(current.GetType());
            foreach (JProperty member in members.Properties())
            {
                JsonProperty property = contract.Properties.GetClosestMatchProperty(member.Name);
                if (property == null || property.Ignored || !property.Readable)
                {
                    continue;
                }

                object before = property.ValueProvider.GetValue(current);
                SetMember(current, property, Apply(before, property.PropertyType, member.Value), before);
            }
        }

        return current;
    }

    private static void SetMember(object owner, JsonProperty property, object after, object before)
    {
        if ((!ReferenceEquals(after, before) || property.PropertyType.IsValueType) && property.Writable)
        {
            property.ValueProvider.SetValue(owner, after);
        }
    }

    /// <summary>The whole value written over <paramref name="current"/>: into it, member by member, where it is an object, a dictionary or a list.</summary>
    private static object Replace(object current, Type type, JToken whole)
    {
        if (current == null || whole.Type == JTokenType.Null || IsPlain(current.GetType()))
        {
            return whole.ToObject(type, Serializer);
        }

        if (IsStack(current) && whole is JArray)
        {
            return ApplyToStack(current, Whole(whole));
        }

        switch (current)
        {
            case IDictionary dictionary when whole is JObject entries:
            {
                (Type keyType, Type valueType) = DictionaryTypes(dictionary.GetType());
                HashSet<object> keep = new HashSet<object>();
                foreach (JProperty entry in entries.Properties())
                {
                    object key = Key(entry.Name, keyType);
                    keep.Add(key);
                    object before = dictionary.Contains(key) ? dictionary[key] : null;
                    object after = Replace(before, valueType, entry.Value);
                    if (!ReferenceEquals(before, after) || valueType.IsValueType)
                    {
                        dictionary[key] = after;
                    }
                }

                foreach (object key in dictionary.Keys.Cast<object>().Where(k => !keep.Contains(k)).ToList())
                {
                    dictionary.Remove(key);
                }

                return current;
            }
            case Array array when whole is JArray items && items.Count == array.Length:
            {
                Type element = array.GetType().GetElementType();
                for (int i = 0; i < array.Length; i++)
                {
                    array.SetValue(Replace(array.GetValue(i), element, items[i]), i);
                }

                return current;
            }
            case Array:
                return whole.ToObject(type, Serializer);
            case IList list when whole is JArray items:
                ReplaceList(list, items);
                return current;
        }

        if (whole is JObject obj && ObjectContract(current.GetType()) is { } contract)
        {
            foreach (JProperty member in obj.Properties())
            {
                JsonProperty property = contract.Properties.GetClosestMatchProperty(member.Name);
                if (property == null || property.Ignored || !property.Readable)
                {
                    continue;
                }

                object before = property.ValueProvider.GetValue(current);
                SetMember(current, property, Replace(before, property.PropertyType, member.Value), before);
            }

            return current;
        }

        return whole.ToObject(type, Serializer);
    }

    /// <summary>A list written whole into the same list: things with ids kept by id (the same objects), others position by position.</summary>
    private static void ReplaceList(IList list, JArray items)
    {
        Type element = ListElement(list.GetType());
        if (Keyed(items) && HasKey(element))
        {
            Dictionary<string, object> byId = new Dictionary<string, object>();
            foreach (object item in list)
            {
                if (item != null && IdOf(item) is { } id)
                {
                    byId[id] = item;
                }
            }

            List<object> rebuilt = items.Select(token => Replace(byId.TryGetValue(Id(token), out object existing) ? existing : null, element, token)).ToList();
            list.Clear();
            foreach (object item in rebuilt)
            {
                list.Add(item);
            }

            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (i < list.Count)
            {
                object before = list[i];
                object after = Replace(before, element, items[i]);
                if (!ReferenceEquals(before, after) || element.IsValueType)
                {
                    list[i] = after;
                }
            }
            else
            {
                list.Add(items[i].ToObject(element, Serializer));
            }
        }

        while (list.Count > items.Count)
        {
            list.RemoveAt(list.Count - 1);
        }
    }

    private static void ApplyToDictionary(IDictionary dictionary, JObject node)
    {
        (Type keyType, Type valueType) = DictionaryTypes(dictionary.GetType());
        if (node[Removed] is JArray removed)
        {
            foreach (JToken name in removed)
            {
                dictionary.Remove(Key((string)name, keyType));
            }
        }

        if (node[Members] is JObject members)
        {
            foreach (JProperty member in members.Properties())
            {
                object key = Key(member.Name, keyType);
                object before = dictionary.Contains(key) ? dictionary[key] : null;
                object after = Apply(before, valueType, member.Value);
                if (!ReferenceEquals(before, after) || valueType.IsValueType || !dictionary.Contains(key))
                {
                    dictionary[key] = after;
                }
            }
        }
    }

    private static void ApplyToKeyedList(IList list, JObject node)
    {
        Type element = ListElement(list.GetType());
        if (!HasKey(element))
        {
            throw new InvalidOperationException($"a change by id to a list of {element.Name}, which have none");
        }

        Dictionary<string, int> index = new Dictionary<string, int>();
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null && IdOf(list[i]) is { } id)
            {
                index[id] = i;
            }
        }

        if (node[Removed] is JArray removed)
        {
            foreach (int i in removed.Select(t => (string)t).Where(index.ContainsKey).Select(id => index[id]).OrderByDescending(i => i))
            {
                list.RemoveAt(i);
            }

            index.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                index[IdOf(list[i])] = i;
            }
        }

        if (node[Members] is JObject members)
        {
            foreach (JProperty member in members.Properties())
            {
                if (index.TryGetValue(member.Name, out int i))
                {
                    object before = list[i];
                    object after = Apply(before, element, member.Value);
                    if (!ReferenceEquals(before, after) || element.IsValueType)
                    {
                        list[i] = after;
                    }
                }
                else
                {
                    index[member.Name] = list.Count;
                    list.Add(Apply(null, element, member.Value));
                }
            }
        }

        if (node[Order] is JArray order)
        {
            Dictionary<string, object> byId = list.Cast<object>().ToDictionary(IdOf);
            List<object> ordered = order.Select(t => (string)t).Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            ordered.AddRange(list.Cast<object>().Where(item => !ordered.Contains(item)));
            list.Clear();
            foreach (object item in ordered)
            {
                list.Add(item);
            }
        }
    }

    private static bool IsStack(object value) => value != null && value.GetType().IsGenericType && value.GetType().GetGenericTypeDefinition() == typeof(Stack<>);

    /// <summary>
    /// A stack is saved as a list from its top down: changed as that list (its objects kept by position), then pushed
    /// again from the bottom up, so it holds the same objects in the same order.
    /// </summary>
    private static object ApplyToStack(object stack, JObject node)
    {
        Type type = stack.GetType();
        Type element = type.GetGenericArguments()[0];
        List<object> items = ((IEnumerable)stack).Cast<object>().ToList();
        if (node.TryGetValue(Set, out JToken whole))
        {
            if (whole is not JArray list)
            {
                return whole.ToObject(type, Serializer);
            }

            items = list.Select((token, i) => Replace(i < items.Count ? items[i] : null, element, token)).ToList();
        }
        else if (node[Items] is JObject changes)
        {
            foreach (JProperty change in changes.Properties())
            {
                int i = int.Parse(change.Name, CultureInfo.InvariantCulture);
                if (i < 0 || i >= items.Count)
                {
                    throw new InvalidOperationException($"a change to item {i} of a stack of {items.Count}");
                }

                items[i] = Apply(items[i], element, change.Value);
            }
        }
        else
        {
            throw new InvalidOperationException($"a change by member to a stack of {element.Name}");
        }

        type.GetMethod("Clear").Invoke(stack, null);
        MethodInfo push = type.GetMethod("Push");
        for (int i = items.Count - 1; i >= 0; i--)
        {
            push.Invoke(stack, new[] { items[i] });
        }

        return stack;
    }

    // ---- types ----

    private static bool IsPlain(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime);

    internal static JsonObjectContract ObjectContract(Type type) => Serializer.ContractResolver.ResolveContract(type) as JsonObjectContract;


    private static (Type key, Type value) DictionaryTypes(Type type)
    {
        Type generic = type.GetInterfaces().Concat(new[] { type }).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
        Type[] arguments = generic?.GetGenericArguments() ?? new[] { typeof(object), typeof(object) };
        return (arguments[0], arguments[1]);
    }

    internal static Type ListElement(Type type)
    {
        Type generic = type.GetInterfaces().Concat(new[] { type }).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>));
        return generic?.GetGenericArguments()[0] ?? typeof(object);
    }

    private static object Key(string name, Type keyType)
    {
        if (keyType == typeof(string) || keyType == typeof(object))
        {
            return name;
        }

        if (keyType.IsEnum)
        {
            return Enum.Parse(keyType, name);
        }

        if (keyType == typeof(UnityEngine.Vector2Int))
        {
            // Unity writes it "(x, y)"
            string[] parts = name.Trim('(', ')', ' ').Split(',');
            return new UnityEngine.Vector2Int(int.Parse(parts[0].Trim(), CultureInfo.InvariantCulture), int.Parse(parts[1].Trim(), CultureInfo.InvariantCulture));
        }

        if (keyType == typeof(UnityEngine.Vector3Int))
        {
            // W-02: the world map's fields, towns, modifiers, events and seals, "(x, y, z)"
            string[] parts = name.Trim('(', ')', ' ').Split(',');
            return new UnityEngine.Vector3Int(int.Parse(parts[0].Trim(), CultureInfo.InvariantCulture), int.Parse(parts[1].Trim(), CultureInfo.InvariantCulture),
                int.Parse(parts[2].Trim(), CultureInfo.InvariantCulture));
        }

        return TypeDescriptor.GetConverter(keyType).ConvertFromInvariantString(name);
    }
}
