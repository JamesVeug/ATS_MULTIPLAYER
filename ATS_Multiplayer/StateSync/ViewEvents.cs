using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UniRx;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// R-04's hooks: a guest's views told of a change the host's game made. A view that waits for a service's event (a season
/// changed, a good discovered) redraws only when it is raised, but the same event also wakes the simulation's listeners,
/// which would change the guest's state by themselves (the host's game has already done that, and its outcome comes as
/// state). So the event goes to the view listeners only: each listener of the subject is followed to the code that
/// subscribed it (through UniRx's operators and the game's helpers) and classed as <see cref="GuestSimulation.IsSimulation"/>
/// classes an update.
/// </summary>
internal static class ViewEvents
{
    private static readonly Dictionary<string, int> s_Told = new();
    private static readonly Dictionary<string, int> s_Skipped = new();

    /// <summary>Listeners the guest never tells, though their code is not the simulation's: they change things or pause.</summary>
    private static readonly HashSet<string> NeverTold = new()
    {
        "Eremite.Controller.AutopauseController",
        "Eremite.Controller.Corsair.CorsairGameController",
        // Adds the glade's exploration to the state as it hears of the opening: the host's comes with the map
        "Eremite.Glades.Controller.GladesIndicatorsController",
        // E-01: on the result, moves the tutorial's phase and gives its rewards: the host's game does
        "Eremite.Tutorial.Controllers.GameTutorialController",
    };

    /// <summary>The subject's view listeners told of <paramref name="value"/>; its other listeners not.</summary>
    public static void Raise<T>(Subject<T> subject, T value)
    {
        if (subject == null)
        {
            return;
        }

        foreach (IObserver<T> observer in Observers<T>.Of(subject))
        {
            Deliver(observer, value);
        }
    }

    /// <summary>The property's value set, and its view listeners told; its other listeners not.</summary>
    public static void Set<T>(ReactiveProperty<T> property, T value)
    {
        if (property == null || EqualityComparer<T>.Default.Equals(property.Value, value))
        {
            return;
        }

        Observers<T>.SetQuietly(property, value);
        foreach (IObserver<T> observer in Observers<T>.Of(property))
        {
            Deliver(observer, value);
        }
    }

    private static void Deliver<T>(IObserver<T> observer, T value)
    {
        Type owner = Owner(observer, 0);
        string name = owner?.FullName ?? "(unknown)";
        if (owner == null || GuestSimulation.IsSimulation(owner) || NeverTold.Contains(name))
        {
            s_Skipped[name] = s_Skipped.TryGetValue(name, out int skipped) ? skipped + 1 : 1;
            return;
        }

        s_Told[name] = s_Told.TryGetValue(name, out int told) ? told + 1 : 1;
        try
        {
            observer.OnNext(value);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"A view ({name}) failed on the host's change: {e.Message}");
        }
    }

    // ---- who subscribed ----

    /// <summary>The type whose code a listener runs: the first method along it outside UniRx, the system and the helpers.</summary>
    private static Type Owner(object observer, int depth)
    {
        if (observer == null || depth > 8)
        {
            return null;
        }

        List<FieldInfo> fields = Fields(observer.GetType());
        foreach (FieldInfo field in fields)
        {
            if (field.GetValue(observer) is Delegate action && OwnerOf(action, depth) is { } owner)
            {
                return owner;
            }
        }

        // Then down the chain: the next observer of an operator, a closure the helpers made
        foreach (FieldInfo field in fields)
        {
            object value = field.GetValue(observer);
            if (value != null && value is not Delegate && (IsObserver(value.GetType()) || IsClosure(value.GetType())) && Owner(value, depth + 1) is { } owner)
            {
                return owner;
            }
        }

        return null;
    }

    private static Type OwnerOf(Delegate action, int depth)
    {
        foreach (Delegate single in action.GetInvocationList())
        {
            Type declaring = Outer(single.Method.DeclaringType);
            if (declaring != null && !IsHelper(declaring))
            {
                return declaring;
            }

            if (single.Target != null && Owner(single.Target, depth + 1) is { } owner)
            {
                return owner;
            }
        }

        return null;
    }

    private static readonly Dictionary<Type, List<FieldInfo>> s_Fields = new();

    private static List<FieldInfo> Fields(Type type)
    {
        if (!s_Fields.TryGetValue(type, out List<FieldInfo> fields))
        {
            fields = new List<FieldInfo>();
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                fields.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            }

            s_Fields[type] = fields;
        }

        return fields;
    }

    private static bool IsObserver(Type type) => type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IObserver<>));

    private static bool IsClosure(Type type) => type.Name.Contains("<>") || type.Name.Contains("DisplayClass");

    private static Type Outer(Type type)
    {
        while (type?.DeclaringType != null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    private static bool IsHelper(Type type)
    {
        string ns = type.Namespace ?? "";
        return ns.StartsWith("UniRx", StringComparison.Ordinal) || ns.StartsWith("System", StringComparison.Ordinal) ||
               ns.StartsWith("Cysharp", StringComparison.Ordinal) || type.Assembly == typeof(ViewEvents).Assembly ||
               type.FullName == "Eremite.UniRxExtensions";
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["told"] = s_Told.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => (object)p.Value),
        ["skipped"] = s_Skipped.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => (object)p.Value),
    };

    /// <summary>The listeners of a UniRx subject or reactive property, read from their private fields.</summary>
    private static class Observers<T>
    {
        private static readonly FieldInfo SubjectOut = AccessTools.Field(typeof(Subject<T>), "outObserver");
        private static readonly Type ListObserverType = AccessTools.TypeByName("UniRx.InternalUtil.ListObserver`1")?.MakeGenericType(typeof(T));
        private static readonly FieldInfo ListObservers = ListObserverType != null ? AccessTools.Field(ListObserverType, "_observers") : null;
        private static readonly FieldInfo PropertyValue = AccessTools.Field(typeof(ReactiveProperty<T>), "value");
        private static readonly FieldInfo PropertyRoot = AccessTools.Field(typeof(ReactiveProperty<T>), "root");
        private static readonly Type NodeType = AccessTools.TypeByName("UniRx.ObserverNode`1")?.MakeGenericType(typeof(T));
        private static readonly FieldInfo NodeObserver = NodeType != null ? AccessTools.Field(NodeType, "observer") : null;
        private static readonly PropertyInfo NodeNext = NodeType != null ? AccessTools.Property(NodeType, "Next") : null;
        private static readonly FieldInfo NodeNextField = NodeType != null && NodeNext == null ? AccessTools.Field(NodeType, "Next") : null;

        public static List<IObserver<T>> Of(Subject<T> subject)
        {
            List<IObserver<T>> observers = new List<IObserver<T>>();
            object out_ = SubjectOut.GetValue(subject);
            if (out_ != null && ListObserverType != null && ListObserverType.IsInstanceOfType(out_))
            {
                object list = ListObservers.GetValue(out_);
                if (AccessTools.Property(list.GetType(), "Data")?.GetValue(list) is IObserver<T>[] data)
                {
                    observers.AddRange(data);
                }
            }
            else if (out_ is IObserver<T> single && !single.GetType().Name.StartsWith("EmptyObserver", StringComparison.Ordinal))
            {
                observers.Add(single);
            }

            return observers;
        }

        public static List<IObserver<T>> Of(ReactiveProperty<T> property)
        {
            List<IObserver<T>> observers = new List<IObserver<T>>();
            for (object node = PropertyRoot.GetValue(property); node != null; node = NodeNext != null ? NodeNext.GetValue(node) : NodeNextField?.GetValue(node))
            {
                if (NodeObserver.GetValue(node) is IObserver<T> observer)
                {
                    observers.Add(observer);
                }
            }

            return observers;
        }

        public static void SetQuietly(ReactiveProperty<T> property, T value) => PropertyValue.SetValue(property, value);
    }
}
