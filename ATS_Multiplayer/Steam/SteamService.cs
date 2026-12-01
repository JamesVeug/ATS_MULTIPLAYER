using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Service;
using Steamworks;

namespace ATS_Multiplayer.Steam;

/// <summary>
/// N-01: the shared host-relay protocol (<see cref="HostRelayService"/>) over Steam, on the Steamworks.NET the game ships and
/// starts itself (its <c>SteamManager</c>, whose Update runs Steam's callbacks every frame). The same shape as the Tales of
/// the Shire mod's Steam layer (which is on another Steam wrapper):
/// <list type="bullet">
/// <item>A room is a Steam lobby plus one connection from every guest to the host over Steam's relay network
/// (<c>ISteamNetworkingSockets</c>, peer to peer by Steam ID: no address, no open port).</item>
/// <item>The lobby only makes the room findable: its data holds the room's name, the host's Steam ID and the relay
/// protocol's version. Everything else goes over the connections, and Steam vouches for who is at the other end.</item>
/// </list>
/// Split in two: this file (the connections) and <c>SteamService.Rooms.cs</c> (connecting, creating and joining).
/// </summary>
internal partial class SteamService : HostRelayService
{
    protected override string LayerName => "SteamService";

    /// <summary>
    /// Steam runs in this game: the game's <c>SteamManager</c> was made (only a copy started on Steam makes it: the game's
    /// platform service) and its Steam start succeeded. Never <c>SteamManager.Initialized</c>: its getter makes a manager when
    /// there is none, which on a copy from another store fails to find Steam and quits the game.
    /// </summary>
    public static bool SteamRunning => SteamManager.s_instance != null && SteamManager.s_instance.m_bInitialized;

    protected override bool TransportValid => SteamRunning;

    protected override string LocalUserID => SteamRunning ? SteamUser.GetSteamID().m_SteamID.ToString() : "";

    protected override string LocalDefaultName => SteamRunning ? SteamFriends.GetPersonaName() : "Player";

    /// <summary>Steam refuses messages over 512 KB (k_cbMaxSteamNetworkingSocketsMessageSizeSend).</summary>
    protected override int MaxChunkSize => 256 * 1024;

    /// <summary>250 is the most members a Steam lobby can have.</summary>
    protected override int MaxPlayersCap => 250;

    private const int ReceiveBatch = 64;
    private readonly IntPtr[] m_Received = new IntPtr[ReceiveBatch];

    private Callback<SteamNetConnectionStatusChangedCallback_t> m_StatusChanged;

    // The host's listen socket and the poll group every guest's connection is read through
    private HSteamListenSocket m_Listen = HSteamListenSocket.Invalid;
    private HSteamNetPollGroup m_PollGroup = HSteamNetPollGroup.Invalid;

    // A guest's connection to its host
    private HSteamNetConnection m_HostConnection = HSteamNetConnection.Invalid;

    /// <summary>Messages and bytes this layer has sent and received over Steam (for the status).</summary>
    public long MessagesSent { get; private set; }
    public long MessagesReceived { get; private set; }
    public long BytesSent { get; private set; }
    public long BytesReceived { get; private set; }

    /// <summary>Steam's callback for every connection of this process: the host's guests and a guest's host.</summary>
    private void EnsureCallbacks()
    {
        if (m_StatusChanged == null && SteamRunning)
        {
            m_StatusChanged = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnStatusChanged);
        }
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        m_StatusChanged?.Dispose();
        m_StatusChanged = null;
        DisposeFriends();
    }

    private static object Key(HSteamNetConnection connection) => connection.m_HSteamNetConnection;

    // Runs inside SteamAPI.RunCallbacks, on the main thread (the game's SteamManager.Update)
    private void OnStatusChanged(SteamNetConnectionStatusChangedCallback_t change)
    {
        try
        {
            HSteamNetConnection connection = change.m_hConn;
            SteamNetConnectionInfo_t info = change.m_info;
            ESteamNetworkingConnectionState state = info.m_eState;

            if (IsHosting && m_Listen != HSteamListenSocket.Invalid && info.m_hListenSocket == m_Listen)
            {
                HostStatusChanged(connection, info, state);
                return;
            }

            if (connection == m_HostConnection && m_HostConnection != HSteamNetConnection.Invalid)
            {
                ClientStatusChanged(connection, info, state);
                return;
            }

            // A connection of a room already left: closed from this side too, so Steam can forget it
            if (state is ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
                or ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
            {
                SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
            }
            else if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting && info.m_hListenSocket != HSteamListenSocket.Invalid)
            {
                SteamNetworkingSockets.CloseConnection(connection, 0, "Not hosting a room", false);
            }
        }
        catch (Exception e)
        {
            LogError("Error in Steam's connection callback: " + e);
        }
    }

    private void HostStatusChanged(HSteamNetConnection connection, SteamNetConnectionInfo_t info, ESteamNetworkingConnectionState state)
    {
        switch (state)
        {
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
            {
                CSteamID steamId = info.m_identityRemote.GetSteamID();
                if (!steamId.IsValid())
                {
                    LogWarning("Refusing a connection that has no Steam ID.");
                    SteamNetworkingSockets.CloseConnection(connection, 0, "No Steam ID", false);
                    return;
                }

                if (!HostCanAdmit(out string refusal))
                {
                    Log("Refusing " + steamId + ": " + refusal + ".");
                    SteamNetworkingSockets.CloseConnection(connection, 0, refusal, false);
                    return;
                }

                EResult accepted = SteamNetworkingSockets.AcceptConnection(connection);
                if (accepted != EResult.k_EResultOK)
                {
                    LogWarning("Could not accept the connection from " + steamId + ": " + accepted);
                    SteamNetworkingSockets.CloseConnection(connection, 0, "Could not accept", false);
                    return;
                }

                SteamNetworkingSockets.SetConnectionPollGroup(connection, m_PollGroup);
                HostAddPeer(Key(connection), connection, steamId.m_SteamID.ToString(), "Steam user " + steamId, OperationTimeoutSeconds + HelloTimeoutSeconds);
                break;
            }

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                HostPeerConnected(HostFindPeer(Key(connection)));
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                // Steam keeps a closed connection until it is closed from this side too
                SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
                HostPeerDisconnected(Key(connection), state + " / " + info.m_eEndReason + " " + info.m_szEndDebug);
                break;
        }
    }

    private void ClientStatusChanged(HSteamNetConnection connection, SteamNetConnectionInfo_t info, ESteamNetworkingConnectionState state)
    {
        if (!IsClientRole || HostPeer == null)
        {
            return;
        }

        switch (state)
        {
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                ClientConnectedToHost();
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
                // ClosedByPeer: the host closed it (left the room). ProblemDetectedLocally: the connection died (a timeout,
                // the network gone), so the game tries to get back in
                ClientHostDisconnected(state + " / " + info.m_eEndReason + " " + info.m_szEndDebug, false,
                    state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                break;
        }
    }

    // ---- the relay's transport ----

    protected override void TransportReceive()
    {
        if (!SteamRunning)
        {
            return;
        }

        if (IsHostRole)
        {
            if (m_PollGroup == HSteamNetPollGroup.Invalid)
            {
                return;
            }

            int count;
            while ((count = SteamNetworkingSockets.ReceiveMessagesOnPollGroup(m_PollGroup, m_Received, ReceiveBatch)) > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    byte[] data = Take(m_Received[i], out HSteamNetConnection from);
                    PeerReceived(HostFindPeer(Key(from)), data, 0, data.Length);
                }
            }
        }
        else if (m_HostConnection != HSteamNetConnection.Invalid)
        {
            int count;
            while (m_HostConnection != HSteamNetConnection.Invalid
                   && (count = SteamNetworkingSockets.ReceiveMessagesOnConnection(m_HostConnection, m_Received, ReceiveBatch)) > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    byte[] data = Take(m_Received[i], out _);
                    if (HostPeer != null)
                    {
                        PeerReceived(HostPeer, data, 0, data.Length);
                    }
                }
            }
        }
    }

    /// <summary>A received message's bytes, copied out, and the message handed back to Steam.</summary>
    private byte[] Take(IntPtr pointer, out HSteamNetConnection from)
    {
        SteamNetworkingMessage_t message = SteamNetworkingMessage_t.FromIntPtr(pointer);
        try
        {
            from = message.m_conn;
            byte[] data = new byte[Math.Max(message.m_cbSize, 0)];
            if (data.Length > 0)
            {
                Marshal.Copy(message.m_pData, data, 0, data.Length);
            }

            MessagesReceived++;
            BytesReceived += data.Length;
            return data;
        }
        finally
        {
            SteamNetworkingMessage_t.Release(pointer);
        }
    }

    protected override RelaySendStatus TransportSend(RelayPeer peer, byte[] message, bool reliable)
    {
        HSteamNetConnection connection = (HSteamNetConnection)peer.Link;
        if (connection == HSteamNetConnection.Invalid)
        {
            return RelaySendStatus.Failed;
        }

        EResult result = Send(connection, message, reliable);
        if (result == EResult.k_EResultOK)
        {
            return RelaySendStatus.Sent;
        }

        if (result == EResult.k_EResultLimitExceeded)
        {
            return RelaySendStatus.Full; // its send buffer is full: the relay tries again
        }

        LogWarning("Steam refused a message to " + peer.Label + " (" + result + ").");
        return RelaySendStatus.Failed;
    }

    private EResult Send(HSteamNetConnection connection, byte[] message, bool reliable)
    {
        int flags = reliable ? Constants.k_nSteamNetworkingSend_Reliable : Constants.k_nSteamNetworkingSend_UnreliableNoNagle;
        GCHandle pinned = GCHandle.Alloc(message, GCHandleType.Pinned);
        try
        {
            EResult result = SteamNetworkingSockets.SendMessageToConnection(connection, pinned.AddrOfPinnedObject(), (uint)message.Length, flags, out _);
            if (result == EResult.k_EResultOK)
            {
                MessagesSent++;
                BytesSent += message.Length;
            }

            return result;
        }
        finally
        {
            pinned.Free();
        }
    }

    protected override void TransportClosePeer(RelayPeer peer, string reason, bool linger)
    {
        if (!SteamRunning)
        {
            return;
        }

        HSteamNetConnection connection = (HSteamNetConnection)peer.Link;
        SteamNetworkingSockets.CloseConnection(connection, 0, reason, linger);
        if (connection == m_HostConnection)
        {
            m_HostConnection = HSteamNetConnection.Invalid;
        }
    }

    protected override long TransportPing(RelayPeer peer)
    {
        SteamNetConnectionRealTimeStatus_t status = default;
        SteamNetConnectionRealTimeLaneStatus_t lanes = default;
        return SteamNetworkingSockets.GetConnectionRealTimeStatus((HSteamNetConnection)peer.Link, ref status, 0, ref lanes) == EResult.k_EResultOK
            ? status.m_nPing
            : -1;
    }

    protected override void TransportHideRoom()
    {
        if (m_Lobby != CSteamID.Nil)
        {
            SteamMatchmaking.SetLobbyJoinable(m_Lobby, false);
            SteamMatchmaking.DeleteLobbyData(m_Lobby, LobbyKeyRoom);
        }
    }

    protected override void TransportCloseRoom(bool wasHost)
    {
        bool valid = SteamRunning;
        if (valid)
        {
            if (m_Listen != HSteamListenSocket.Invalid)
            {
                SteamNetworkingSockets.CloseListenSocket(m_Listen);
            }

            if (m_PollGroup != HSteamNetPollGroup.Invalid)
            {
                SteamNetworkingSockets.DestroyPollGroup(m_PollGroup);
            }

            if (m_HostConnection != HSteamNetConnection.Invalid)
            {
                SteamNetworkingSockets.CloseConnection(m_HostConnection, 0, "Left the room", false);
            }

            if (m_Lobby != CSteamID.Nil)
            {
                SteamMatchmaking.LeaveLobby(m_Lobby);
            }
        }

        m_Listen = HSteamListenSocket.Invalid;
        m_PollGroup = HSteamNetPollGroup.Invalid;
        m_HostConnection = HSteamNetConnection.Invalid;
        m_Lobby = CSteamID.Nil;
    }

    protected override void OnHostedRoomPropertiesChanged(RelayRoomProperties changed)
    {
        if (m_Lobby == CSteamID.Nil || !SteamRunning)
        {
            return;
        }

        if (changed.HasMaxPlayers)
        {
            SteamMatchmaking.SetLobbyMemberLimit(m_Lobby, changed.MaxPlayers);
        }

        if (changed.HasIsOpen)
        {
            SteamMatchmaking.SetLobbyJoinable(m_Lobby, changed.IsOpen);
        }
    }

    // ---- the check alone (N-01): Steam's own loopback ----

    /// <summary>
    /// TEST AID (N-01): the send and receive code of this layer through a pair of Steam connections inside this process
    /// (<c>CreateSocketPair</c>, over Steam's network loopback): messages of the given sizes sent each way, reliable and
    /// not, read back with the same calls the relay uses and compared byte for byte. One Steam account can check no more
    /// than this and a lobby: a join needs a second account on another computer.
    /// </summary>
    public Dictionary<string, object> Loopback(int[] sizes, bool reliable)
    {
        if (!SteamRunning)
        {
            throw new InvalidOperationException("Steam is not running in this game");
        }

        SteamNetworkingIdentity a = default;
        SteamNetworkingIdentity b = default;
        if (!SteamNetworkingSockets.CreateSocketPair(out HSteamNetConnection one, out HSteamNetConnection two, true, ref a, ref b))
        {
            throw new InvalidOperationException("Steam could not make a pair of loopback connections");
        }

        List<object> results = new List<object>();
        int ok = 0;
        System.Random random = new System.Random(1234);
        try
        {
            foreach (int size in sizes)
            {
                byte[] sent = new byte[size];
                random.NextBytes(sent);
                EResult result = Send(one, sent, reliable);
                byte[] got = null;
                float deadline = UnityEngine.Time.realtimeSinceStartup + 2f;
                // The loopback delivers within the same call chain or a moment later: poll a few times
                while (got == null && UnityEngine.Time.realtimeSinceStartup < deadline)
                {
                    int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(two, m_Received, 1);
                    if (count > 0)
                    {
                        got = Take(m_Received[0], out _);
                    }
                    else
                    {
                        System.Threading.Thread.Sleep(5);
                    }
                }

                bool same = got != null && got.Length == sent.Length && ((ReadOnlySpanEquals(got, sent)));
                ok += same ? 1 : 0;
                results.Add(new Dictionary<string, object> { ["size"] = size, ["send"] = result.ToString(), ["received"] = got?.Length ?? -1, ["same"] = same });
            }
        }
        finally
        {
            SteamNetworkingSockets.CloseConnection(one, 0, "Loopback done", false);
            SteamNetworkingSockets.CloseConnection(two, 0, "Loopback done", false);
        }

        return new Dictionary<string, object> { ["reliable"] = reliable, ["passed"] = ok, ["of"] = sizes.Length, ["messages"] = results };
    }

    private static bool ReadOnlySpanEquals(byte[] x, byte[] y)
    {
        for (int i = 0; i < x.Length; i++)
        {
            if (x[i] != y[i])
            {
                return false;
            }
        }

        return true;
    }

    public Dictionary<string, object> Report() => new()
    {
        ["steamRunning"] = SteamRunning,
        ["steamId"] = LocalUserID,
        ["persona"] = SteamRunning ? SteamFriends.GetPersonaName() : null,
        ["lobby"] = m_Lobby == CSteamID.Nil ? null : m_Lobby.m_SteamID.ToString(),
        ["lobbyRoom"] = m_Lobby == CSteamID.Nil ? null : SteamMatchmaking.GetLobbyData(m_Lobby, LobbyKeyRoom),
        ["listening"] = m_Listen != HSteamListenSocket.Invalid,
        ["connectedToHost"] = m_HostConnection != HSteamNetConnection.Invalid,
        ["messagesSent"] = MessagesSent,
        ["messagesReceived"] = MessagesReceived,
        ["bytesSent"] = BytesSent,
        ["bytesReceived"] = BytesReceived,
        ["lastSearch"] = m_LastSearch,
        ["friends"] = FriendsReport(),
    };
}
