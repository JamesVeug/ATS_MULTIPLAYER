using System.Collections.Generic;
using System.Linq;
using Eremite.Model.Orders;
using Eremite.Model.State;
using Eremite.Services;
using UniRx;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// R-11: the order slots: each order's state, its objectives' progress and its time left. The hook tells the orders' views
/// what the orders service would have raised: an order started (a slot unlocked), picked, completed, failed, or its
/// tracking changed. Orders are kept by id, so the views' references to them stay valid.
/// </summary>
internal sealed class OrdersPart : FieldPart
{
    public OrdersPart() : base(nameof(SettlementState.orders))
    {
    }

    private readonly struct Shown
    {
        public readonly bool Started;
        public readonly bool Picked;
        public readonly bool Completed;
        public readonly bool Tracked;

        public Shown(OrderState order)
        {
            Started = order.started;
            Picked = order.picked;
            Completed = order.completed;
            Tracked = order.tracked;
        }
    }

    public override object Before(SettlementState state) =>
        (state.orders.currentOrders ?? new List<OrderState>()).GroupBy(o => o.id).ToDictionary(g => g.Key, g => new Shown(g.First()));

    public override void After(SettlementState state, object before)
    {
        Dictionary<int, Shown> was = (Dictionary<int, Shown>)before;
        if (Services.OrdersService is not OrdersService orders || state.orders.currentOrders == null)
        {
            return;
        }

        // In the order the game raises them for one order: started, picked, then done
        foreach (OrderState order in state.orders.currentOrders.ToList())
        {
            Shown then = was.TryGetValue(order.id, out Shown shown) ? shown : default;
            if (order.started && !then.Started)
            {
                ViewEvents.Raise(orders.orderStartedSubject, order);
            }

            if (order.picked && !then.Picked)
            {
                ViewEvents.Raise(orders.orderPickedSubject, order);
            }

            if (order.completed && !then.Completed)
            {
                ViewEvents.Raise(order.isFailed ? orders.orderFailedSubject : orders.orderCompletedSubject, order);
            }

            if (order.tracked != then.Tracked && then.Picked)
            {
                ViewEvents.Raise(orders.orderTrackingSubject, order);
            }
        }
    }
}

/// <summary>
/// R-11: the blueprints from reputation: the pick waiting, rerolls, wildcards. The reputation reward button counts the
/// picks waiting from the service's property, which a guest's service no longer recounts: it is set here, and after each
/// change of the reputation (<see cref="ObjectivesPart"/>).
/// </summary>
internal sealed class ReputationRewardsPart : FieldPart
{
    public ReputationRewardsPart() : base(nameof(SettlementState.reputationRewards), 1f)
    {
    }

    public override void After(SettlementState state, object before) => RefreshWaiting();

    /// <summary>The blueprint picks waiting recounted from the state, as the service counts them, and the views told.</summary>
    public static void RefreshWaiting()
    {
        if (Services.ReputationRewardsService is ReputationRewardsService rewards)
        {
            ViewEvents.Set(rewards.RewardsToCollect, rewards.CountRewardsToCollect());
        }
    }
}

/// <summary>R-11: the newcomers on their way and the groups waiting. The newcomers button is enabled on their arrival and greyed when a group is taken.</summary>
internal sealed class NewcomersPart : FieldPart
{
    public NewcomersPart() : base(nameof(SettlementState.newcomers), 1f)
    {
    }

    public override object Before(SettlementState state) => (state.newcomers.current != null, state.newcomers.id);

    public override void After(SettlementState state, object before)
    {
        (bool waiting, int id) = ((bool, int))before;
        if (Services.NewcomersService is not NewcomersService newcomers)
        {
            return;
        }

        bool waitingNow = state.newcomers.current != null;
        if (waitingNow && (!waiting || id != state.newcomers.id))
        {
            ViewEvents.Raise(newcomers.OnNewcomersArrival, Unit.Default);
        }
        else if (!waitingNow && waiting)
        {
            ViewEvents.Raise(newcomers.OnNewcomersPicked, Unit.Default);
        }
    }
}
