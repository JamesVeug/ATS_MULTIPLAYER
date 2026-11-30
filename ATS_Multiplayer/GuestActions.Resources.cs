using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.MapObjects;
using Eremite.MapObjects.UI;
using Eremite.Model;
using Eremite.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// C-07: trees and resources on a guest. Trees marked or unmarked (the harvest tool's drag, a farm's, the harness's
/// glade path) go by field, a frame's marks as one request (<see cref="GuestBatch"/>); a deposit's or lake's priority,
/// one or all of its kind, a lake's nets taken in (its question asked on the guest) and the order of its goods, by field.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> ResourceActions() => new[]
    {
        A(typeof(NaturalResource), nameof(NaturalResource.Mark), "mark trees", null, batch: true,
            request: (t, _) => ("mark", new JObject { ["mark"] = true, ["fields"] = new JArray { FieldArray(((NaturalResource)t).Field) } }),
            when: (t, _) => MarkWanted((NaturalResource)t, true), stopped: (t, _, asked) => MarkShown((NaturalResource)t, true, asked)),
        A(typeof(NaturalResource), nameof(NaturalResource.Unmark), "unmark trees", null, batch: true,
            request: (t, _) => ("mark", new JObject { ["mark"] = false, ["fields"] = new JArray { FieldArray(((NaturalResource)t).Field) } }),
            when: (t, _) => MarkWanted((NaturalResource)t, false), stopped: (t, _, asked) => MarkShown((NaturalResource)t, false, asked)),

        A(typeof(DepositsService), nameof(DepositsService.ChangePriorityTo), "change a deposit's priority", null,
            request: (_, a) => MapPriority("depositPrio", ((ResourceDeposit)a[0]).Field, (int)a[1], all: false)),
        A(typeof(DepositsService), nameof(DepositsService.ChangeGlobalPriorityTo), "change the deposits' priority", null,
            request: (_, a) => MapPriority("depositPrio", ((ResourceDeposit)a[0]).Field, (int)a[1], all: true)),
        A(typeof(LakesService), nameof(LakesService.ChangePriorityTo), "change a lake's priority", null,
            request: (_, a) => MapPriority("lakePrio", ((Lake)a[0]).Field, (int)a[1], all: false)),
        A(typeof(LakesService), nameof(LakesService.ChangeGlobalPriorityTo), "change the lakes' priority", null,
            request: (_, a) => MapPriority("lakePrio", ((Lake)a[0]).Field, (int)a[1], all: true)),

        A(typeof(Lake), nameof(Lake.ForceDeplition), "take a lake's nets in", null, request: (l, _) => MapObjectRequest("lakeNets", ((Lake)l).Field)),
        A(typeof(LakePanel), "OnGoodPrioChanged", "change a lake's goods", null,
            request: (p, a) => ((LakePanel)p).current == null ? (null, null) : ("lakeGood", new JObject
            {
                ["x"] = ((LakePanel)p).current.Field.x,
                ["y"] = ((LakePanel)p).current.Field.y,
                ["good"] = ((Good)a[0]).name,
                ["up"] = (int)a[1] > 0,
            })),
    };

    /// <summary>A field as [x, y]. (A list of them is built with an initializer: <c>new JArray(JArray)</c> is Json.NET's copy, which flattens.)</summary>
    private static JArray FieldArray(Vector2Int field) => new JArray(field.x, field.y);

    /// <summary>What each tree was last asked to be, and when: the harvest tool's brush marks the trees under it every frame it is held.</summary>
    private static readonly Dictionary<Vector2Int, (bool mark, float at)> s_MarksAsked = new();

    /// <summary>A mark worth asking: the tree is not so already, and was not asked so within the last few seconds (its state is on its way).</summary>
    private static bool MarkWanted(NaturalResource tree, bool mark)
    {
        if (tree.IsMarked() == mark)
        {
            return false;
        }

        return !s_MarksAsked.TryGetValue(tree.Field, out (bool mark, float at) asked) || asked.mark != mark || Time.unscaledTime - asked.at > 3f;
    }

    /// <summary>The brush's feedback at once on the guest's screen (the tree's highlight only, a view): its mark comes with the host's map.</summary>
    private static void MarkShown(NaturalResource tree, bool mark, int asked)
    {
        if (asked == 0)
        {
            return;
        }

        s_MarksAsked[tree.Field] = (mark, Time.unscaledTime);
        if (mark)
        {
            tree.HighlightForHarvest();
        }
        else
        {
            tree.UnHighlightFromHarvest();
        }
    }

    private static (string, JObject) MapPriority(string kind, Vector2Int field, int priority, bool all) =>
        (kind, new JObject { ["x"] = field.x, ["y"] = field.y, ["priority"] = priority, ["all"] = all });

    private static void RegisterResourceHandlers()
    {
        ActionSyncService.Handle("mark", args =>
        {
            ResourcesService resources = (ResourcesService)Services.ResourcesService;
            bool mark = args.Value<bool>("mark");
            int done = 0;
            foreach (JArray f in (args["fields"] as JArray ?? new JArray()).OfType<JArray>().Take(5000))
            {
                Vector2Int field = new(f.Value<int>(0), f.Value<int>(1));
                if (!resources.NaturalResources.TryGetValue(field, out NaturalResource tree))
                {
                    continue;
                }

                // As the harvest tool marks one: the tree's own Mark or Unmark (nothing when it already is)
                if (mark)
                {
                    tree.Mark();
                }
                else
                {
                    tree.Unmark();
                }

                done++;
            }

            return done > 0 ? null : "those trees are no longer there";
        });

        ActionSyncService.Handle("depositPrio", args =>
        {
            DepositsService deposits = (DepositsService)Services.DepositsService;
            if (!deposits.Deposits.TryGetValue(FieldOf(args), out ResourceDeposit deposit))
            {
                return "that deposit is no longer there";
            }

            if (args.Value<bool>("all"))
            {
                deposits.ChangeGlobalPriorityTo(deposit, args.Value<int>("priority"));
            }
            else
            {
                deposits.ChangePriorityTo(deposit, args.Value<int>("priority"));
            }

            return null;
        });

        ActionSyncService.Handle("lakePrio", args =>
        {
            LakesService lakes = (LakesService)Services.LakesService;
            if (!lakes.Lakes.TryGetValue(FieldOf(args), out Lake lake))
            {
                return "that lake is no longer there";
            }

            if (args.Value<bool>("all"))
            {
                lakes.ChangeGlobalPriorityTo(lake, args.Value<int>("priority"));
            }
            else
            {
                lakes.ChangePriorityTo(lake, args.Value<int>("priority"));
            }

            return null;
        });

        ActionSyncService.Handle("lakeNets", args =>
        {
            LakesService lakes = (LakesService)Services.LakesService;
            if (!lakes.Lakes.TryGetValue(FieldOf(args), out Lake lake))
            {
                return "that lake is no longer there";
            }

            lake.ForceDeplition();
            return null;
        });

        ActionSyncService.Handle("lakeGood", args =>
        {
            LakesService lakes = (LakesService)Services.LakesService;
            if (!lakes.Lakes.TryGetValue(FieldOf(args), out Lake lake))
            {
                return "that lake is no longer there";
            }

            string good = args.Value<string>("good");
            if (!lake.State.goods.goods.ContainsKey(good))
            {
                return "that lake holds none of that good";
            }

            // As the lake panel's arrows: the good a place up or down in the lake's order
            lake.State.goods.goods.ShiftElement(good, args.Value<bool>("up"));
            return null;
        });
    }
}
