using System;
using System.Collections.Generic;
using System.Linq;
using Eremite;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// P-07: each player's avatar, a picture beside their name wherever the others see it. The choices are the game's own
/// portraits, which every copy has (DLC art included): each species' round icon and each trader's portrait. A choice is
/// known by its key ("race:Beaver", "trader:…"), which is all that travels (with the roster's player state, U-05); the
/// player's pick is kept in the setting Avatar, and with none (or one this build does not know) a player has the species
/// icon their actor falls on.
/// </summary>
internal static class Avatars
{
    public sealed class Choice
    {
        public string Key;
        public string Name;
        public Sprite Sprite;
    }

    private static List<Choice> s_All;

    /// <summary>Every avatar a player may pick, the species first; empty until the game's settings are up.</summary>
    public static List<Choice> All
    {
        get
        {
            if (s_All is { Count: > 0 })
            {
                return s_All;
            }

            List<Choice> all = new();
            try
            {
                if (MB.Settings == null)
                {
                    return all;
                }

                foreach (var race in MB.Settings.Races ?? Array.Empty<Eremite.Model.RaceModel>())
                {
                    if (race != null && race.isActive && race.roundIcon != null)
                    {
                        all.Add(new Choice { Key = "race:" + race.Name, Name = race.displayName.Text, Sprite = race.roundIcon });
                    }
                }

                foreach (var trader in MB.Settings.traders ?? Array.Empty<Eremite.Model.Trade.TraderModel>())
                {
                    if (trader != null && trader.isActive && trader.icon != null && all.All(c => c.Sprite != trader.icon))
                    {
                        all.Add(new Choice { Key = "trader:" + trader.Name, Name = trader.displayName.Text, Sprite = trader.icon });
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not list the avatars: {e.Message}");
            }

            s_All = all;
            return all;
        }
    }

    public static Choice Find(string key) => string.IsNullOrEmpty(key) ? null : All.FirstOrDefault(c => c.Key == key);

    /// <summary>The avatar a player has with none picked: a species icon by their actor (or this game's player ID before a session).</summary>
    public static string Default(int actor)
    {
        List<Choice> races = All.Where(c => c.Key.StartsWith("race:")).ToList();
        return races.Count == 0 ? null : races[Math.Abs(actor) % races.Count].Key;
    }

    /// <summary>This player's avatar: the setting's when it is one this build knows, else the default.</summary>
    public static string Local(int actor) => Find(Configs.Avatar) != null ? Configs.Avatar : Default(actor);

    /// <summary>A player's avatar as this game knows it: its own for the local player, the one they told for another.</summary>
    public static string KeyOf(IPlayer player)
    {
        if (player == null)
        {
            return null;
        }

        if (player.IsLocal)
        {
            return Local(player.ActorID);
        }

        string told = Session.Instance?.Roster?.Of(player)?.Avatar;
        return Find(told) != null ? told : Default(player.ActorID);
    }

    /// <summary>A player's avatar by their actor, or null when no such player is in the session.</summary>
    public static string KeyOfActor(int actor)
    {
        IPlayer player = actor < 0 ? null : Session.Instance?.Players().FirstOrDefault(p => p.ActorID == actor);
        return player == null ? null : KeyOf(player);
    }

    public static Sprite SpriteOf(string key) => Find(key)?.Sprite;

    public static Sprite SpriteOf(IPlayer player) => SpriteOf(KeyOf(player));
}
