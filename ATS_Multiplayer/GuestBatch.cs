using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-07: a guest's calls of one frame that share a request merged into one (a drag of the harvest tool marks a tree a
/// call): requests of the same kind whose other members are equal have their arrays joined, and go to the host at the
/// end of the frame (<see cref="ActionSyncService"/>).
/// </summary>
internal static class GuestBatch
{
    private sealed class Pending
    {
        public string Kind;
        public string Words;
        public JObject Args;
        public int Calls;
    }

    private static readonly Dictionary<string, Pending> s_Pending = new();
    private static int s_Merged;
    private static int s_Sent;

    /// <summary>Adds a call to this frame's request of its kind; 1 (as an asked request: it will be).</summary>
    public static int Add(string kind, JObject args, string words)
    {
        string key = kind + "|" + string.Join("|", args.Properties().Where(p => p.Value is not JArray).OrderBy(p => p.Name).Select(p => p.Name + "=" + p.Value.ToString(Newtonsoft.Json.Formatting.None)));
        if (!s_Pending.TryGetValue(key, out Pending pending))
        {
            s_Pending[key] = new Pending { Kind = kind, Words = words, Args = (JObject)args.DeepClone(), Calls = 1 };
            return 1;
        }

        foreach (JProperty array in args.Properties().Where(p => p.Value is JArray))
        {
            if (pending.Args[array.Name] is JArray joined)
            {
                foreach (JToken item in (JArray)array.Value)
                {
                    joined.Add(item.DeepClone());
                }
            }
        }

        pending.Calls++;
        s_Merged++;
        return 1;
    }

    /// <summary>The frame's requests sent (end of every frame on a guest).</summary>
    public static void Flush()
    {
        if (s_Pending.Count == 0)
        {
            return;
        }

        List<Pending> pending = s_Pending.Values.ToList();
        s_Pending.Clear();
        foreach (Pending request in pending)
        {
            string words = request.Calls > 1 ? $"{request.Words} ({request.Calls})" : request.Words;
            if ((Session.Instance?.Actions?.Ask(request.Kind, request.Args, words) ?? 0) > 0)
            {
                s_Sent++;
            }
            else
            {
                GuestActions.SayRefused($"Only the host can {request.Words} for now.");
            }
        }
    }

    public static Dictionary<string, object> Report() => new() { ["sent"] = s_Sent, ["merged"] = s_Merged };
}
