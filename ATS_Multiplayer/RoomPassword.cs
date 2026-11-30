using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ATS_Multiplayer;

/// <summary>
/// N-02: a session's password, on either connection. The host's <b>Room Password</b> setting (empty: none) is the password of
/// the session it hosts; a guest's same setting (the Multiplayer screen's password field) is the one it offers. The password
/// itself never leaves the game: the guest's request for the host's snapshot carries a proof, the SHA-256 of a salt, the
/// room's name (the host's name for it) and the password, and the host compares it with its own before anything else (the
/// build check included, so a player without the password learns nothing of the host's game) and refuses a missing or wrong
/// one with its reason. The check is the host's, so no guest's screen can skip it. As in the Tales of the Shire mod; what
/// it does not do: the password is kept in plain text in the settings file, and a proof seen on the wire would open the same
/// room again (the room's name is in it, so not another).
/// </summary>
internal static class RoomPassword
{
    // Written after the build identity in a snapshot request
    private const byte Format = 1;

    private const string Salt = "ATS.Multiplayer room password";

    public enum Outcome
    {
        /// <summary>The session has no password.</summary>
        Open,
        /// <summary>The guest's proof matches the session's password.</summary>
        Matches,
        /// <summary>The session has a password and the guest offered none.</summary>
        Missing,
        /// <summary>The guest's password is not the session's.</summary>
        Wrong,
    }

    /// <summary>This game's password (the setting, trimmed); empty for none.</summary>
    public static string Current => (Configs.RoomPassword ?? "").Trim();

    public static bool IsSet => Current.Length > 0;

    /// <summary>Joins this game refused as host for a missing or a wrong password.</summary>
    public static int RefusedMissing { get; private set; }
    public static int RefusedWrong { get; private set; }

    /// <summary>The proof of a password for a room: empty for no password.</summary>
    public static byte[] Proof(string roomName, string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Array.Empty<byte>();
        }

        using SHA256 sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(Salt + "\n" + (roomName ?? "") + "\n" + password));
    }

    /// <summary>Writes this game's proof for the room it joins (after the build identity in the snapshot request).</summary>
    public static void WriteProof(BinaryWriter writer, string roomName)
    {
        byte[] proof = Proof(roomName, Current);
        writer.Write(Format);
        writer.Write(proof.Length);
        writer.Write(proof);
    }

    /// <summary>Reads a guest's proof; empty when it sent none.</summary>
    public static byte[] ReadProof(BinaryReader reader)
    {
        try
        {
            if (reader.BaseStream.Position >= reader.BaseStream.Length || reader.ReadByte() != Format)
            {
                return Array.Empty<byte>();
            }

            int length = reader.ReadInt32();
            return length is > 0 and <= 64 ? reader.ReadBytes(length) : Array.Empty<byte>();
        }
        catch (Exception)
        {
            return Array.Empty<byte>();
        }
    }

    /// <summary>The host's check of a guest's proof against this game's password for its room (counted when refused).</summary>
    public static Outcome Check(string roomName, byte[] proof)
    {
        string password = Current;
        if (password.Length == 0)
        {
            return Outcome.Open;
        }

        if (proof == null || proof.Length == 0)
        {
            RefusedMissing++;
            return Outcome.Missing;
        }

        byte[] expected = Proof(roomName, password);
        int difference = expected.Length ^ proof.Length;
        for (int i = 0; i < expected.Length && i < proof.Length; i++)
        {
            difference |= expected[i] ^ proof[i];
        }

        if (difference == 0)
        {
            return Outcome.Matches;
        }

        RefusedWrong++;
        return Outcome.Wrong;
    }

    /// <summary>The refusal's reason in words, as the guest's screen shows it.</summary>
    public static string Reason(Outcome outcome) => outcome switch
    {
        Outcome.Missing => "this session needs a password: type it in the Multiplayer screen and join again",
        Outcome.Wrong => "wrong password",
        _ => null,
    };
}
