using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;

namespace StsLab;

// Render-only canvas items. Neither the game's controls nor their input handlers are changed.
internal sealed class RecommendationMarker : IDisposable
{
    internal enum Side { Above, Left, Right, Below }
    private sealed record Anchor(Control Node, Side Side, Func<bool> Matches);
    private readonly SceneTree tree;
    private readonly Node2D root = new() { Name = "StsLabRecommendation", Visible = false, ZIndex = -1 };
    private readonly Node2D pick = Triangle("Pick", "ffd666");
    private readonly Node2D target = Triangle("Target", "61f2df");
    private readonly CanvasLayer? ownedLayer;
    private PanelContainer? panel;
    private LiveFrame? tracked;
    private Choice? choice;
    private Anchor? primary, secondary;
    private bool disposed;

    public RecommendationMarker(SceneTree tree, Node parent)
    {
        this.tree = tree;
        root.AddChild(pick);
        root.AddChild(target);
        if (parent is CanvasLayer layer)
        {
            panel = layer.GetChildren().OfType<PanelContainer>().FirstOrDefault();
            layer.AddChild(root);
        }
        else
        {
            ownedLayer = new CanvasLayer { Layer = 99 };
            ownedLayer.AddChild(root);
            parent.CallDeferred(Node.MethodName.AddChild, ownedLayer);
        }
    }

    private static Node2D Triangle(string name, string fill)
    {
        var mark = new Node2D { Name = name, Visible = false };
        void Add(float halfWidth, float tip, float back, Color color)
        {
            mark.AddChild(new Polygon2D
            {
                Polygon = new[] { new Vector2(0, tip), new Vector2(-halfWidth, back), new Vector2(halfWidth, back) },
                Color = color, Antialiased = true
            });
        }
        Add(18, 1, -29, new Color("111621"));
        Add(13, -4, -26, new Color(fill));
        return mark;
    }

    private static bool Ready(Control? c) => c is not null && GodotObject.IsInstanceValid(c) &&
        !c.IsQueuedForDeletion() && c.IsInsideTree() && c.IsNodeReady() && c.IsVisibleInTree() &&
        (c is not NClickableControl clickable || clickable.IsEnabled);

    // Only a unique visible control bound to the same native object is a valid anchor.
    // Names, localized labels and ordering are unreliable when cards or monsters repeat.
    private static Anchor? Match<T>(IEnumerable<T> nodes, Func<T, bool> same, Side side,
        Func<T, Control>? hitbox = null) where T : Control
    {
        T? found = null;
        foreach (var node in nodes)
        {
            if (!Ready(node) || !same(node) || !Ready(hitbox?.Invoke(node) ?? node)) continue;
            if (found is not null) return null;
            found = node;
        }
        if (found is null) return null;
        var control = hitbox?.Invoke(found) ?? found;
        return new Anchor(control, side, () => Ready(found) && same(found) &&
            (hitbox is null || ReferenceEquals(control, hitbox(found))));
    }

    private static bool OnScreen(LiveFrame frame, string kind, Control node) =>
        Ready(node) && (frame.UiIdentity + ":").StartsWith($"{kind}:{node.GetInstanceId()}:", StringComparison.Ordinal);

    private static Anchor? Resolve(LiveFrame frame, Choice c)
    {
        var overlay = NOverlayStack.Instance?.Peek() as Control;
        if (c.Kind is ActionKind.UsePotion or ActionKind.DiscardPotion && c.A is PotionModel potion)
        {
            var bar = NRun.Instance?.GlobalUi?.TopBar?.PotionContainer;
            if (!Ready(bar)) return null;
            return Match(bar!.Holders, p => p.HasPotion && ReferenceEquals(p.Potion?.Model, potion)
                && !potion.IsQueued, Side.Below);
        }
        if (c.Kind is ActionKind.EventOption or ActionKind.Leave && c.A is EventOption option &&
            NEventRoom.Instance is { } room && OnScreen(frame, "event", room))
        {
            // Includes Neow and the other Ancient layouts. A dialogue continuation is UI-only.
            return Match(LiveCapture.Descendants<NEventOptionButton>(room),
                b => ReferenceEquals(b.Option, option) && !option.IsLocked, Side.Left);
        }
        if (c.Kind == ActionKind.MapMove && NMapScreen.Instance is { } map && OnScreen(frame, "map", map))
            return Match(LiveCapture.Descendants<NMapPoint>(map),
                p => ReferenceEquals(p.Point, c.A) && p.State == MapPointState.Travelable &&
                     map.IsTravelEnabled && !map.IsTraveling && map.IsNodeOnScreen(p), Side.Above);
        if (c.Kind == ActionKind.RestOption && NRestSiteRoom.Instance is { } rest && OnScreen(frame, "rest", rest))
            return Match(LiveCapture.Descendants<NRestSiteButton>(rest), b => ReferenceEquals(b.Option, c.A), Side.Above);
        if (c.Kind == ActionKind.EndTurn && NCombatRoom.Instance?.Ui?.EndTurnButton is { } end)
            return new Anchor(end, Side.Above, () => ReferenceEquals(NCombatRoom.Instance?.Ui?.EndTurnButton, end));
        if (c.Kind is ActionKind.PlayCard or ActionKind.SelectCard or ActionKind.PickCardReward &&
            c.A is CardModel card)
        {
            if (overlay is null && NPlayerHand.Instance is { } hand &&
                (c.Kind == ActionKind.PlayCard || (hand.IsInCardSelection && OnScreen(frame, "selection", hand))))
                return Match(hand.ActiveHolders, h => ReferenceEquals(h.CardModel, card), Side.Above, h => h.Hitbox);
            if (overlay is not null && (OnScreen(frame, "reward", overlay) || OnScreen(frame, "selection", overlay)))
                return Match(LiveCapture.Descendants<NCardHolder>(overlay), h => ReferenceEquals(h.CardModel, card),
                    Side.Above, h => h.Hitbox);
        }
        if (c.Kind == ActionKind.Leave && NModalContainer.Instance?.OpenModal is NFtue tutorial &&
            OnScreen(frame, "tutorial", tutorial) && LiveTransitions.Confirm(tutorial) is { } confirm)
            return new Anchor(confirm, Side.Above, () => ReferenceEquals(NModalContainer.Instance?.OpenModal, tutorial)
                && ReferenceEquals(LiveTransitions.Confirm(tutorial), confirm));
        if (c.Kind == ActionKind.Leave && overlay is NRewardsScreen screen && OnScreen(frame, "reward", screen))
        {
            var proceed = LiveRewards.ProceedButton(screen);
            bool done = screen.IsComplete, skip = proceed.IsSkip;
            return new Anchor(proceed, Side.Left, () => Ready(screen) && ReferenceEquals(NOverlayStack.Instance?.Peek(), screen)
                && screen.IsComplete == done && proceed.IsSkip == skip && ReferenceEquals(LiveRewards.ProceedButton(screen), proceed));
        }
        if (c.Kind == ActionKind.Leave && overlay is null && NCombatRoom.Instance is { } combatRoom &&
            OnScreen(frame, "combat-proceed", combatRoom))
        {
            var proceed = combatRoom.ProceedButton;
            return new Anchor(proceed, Side.Left, () => Ready(combatRoom) && !CombatManager.Instance.IsInProgress
                && ReferenceEquals(combatRoom.ProceedButton, proceed) && NOverlayStack.Instance?.Peek() is null);
        }
        if (c.Kind == ActionKind.TakeReward && overlay is NRewardsScreen rewards && OnScreen(frame, "reward", rewards))
            return Match(LiveCapture.Descendants<NRewardButton>(rewards), b => ReferenceEquals(b.Reward, c.A), Side.Left);
        if (c.Kind == ActionKind.PickBundle && overlay is NChooseABundleSelectionScreen bundles &&
            OnScreen(frame, "reward", bundles) && c.A is CardModel first)
            return Match(LiveCapture.Descendants<NCardBundle>(bundles),
                b => ReferenceEquals(b.Bundle.FirstOrDefault(), first), Side.Above, b => b.Hitbox);
        if (c.Kind == ActionKind.PickRelic && c.A is RelicModel relic)
        {
            if (overlay is NChooseARelicSelection selection && OnScreen(frame, "relic-selection", selection))
                return Match(LiveCapture.Descendants<NRelicBasicHolder>(selection),
                    h => ReferenceEquals(h.Relic?.Model, relic), Side.Above);
            if (NRun.Instance?.TreasureRoom is { } treasure && OnScreen(frame, "treasure", treasure))
                return Match(LiveCapture.Descendants<NTreasureRoomRelicHolder>(treasure),
                    h => ReferenceEquals(h.Relic?.Model, relic), Side.Above);
        }
        if (c.Kind == ActionKind.ConfirmSelection && c.Label == "Skip card selection" &&
            overlay is NChooseACardSelectionScreen choose && OnScreen(frame, "selection", choose)
            && LiveSelection.SkipButton(choose) is { } skipCard)
            return new Anchor(skipCard, Side.Above, () => ReferenceEquals(NOverlayStack.Instance?.Peek(), choose)
                && ReferenceEquals(LiveSelection.SkipButton(choose), skipCard));
        if (c.Kind == ActionKind.Leave && NMerchantRoom.Instance is { } store &&
            OnScreen(frame, "shop", store) && store.Inventory is { } shelf)
        {
            Control? control = c.Label switch
            {
                "Open shop inventory" when !shelf.IsOpen => store.MerchantButton,
                "Proceed from shop" when !shelf.IsOpen => store.ProceedButton,
                "Leave shop" when shelf.IsOpen => LiveShop.BackButton(shelf),
                _ => null
            };
            bool opened=shelf.IsOpen;
            if (control != null) return new Anchor(control,Side.Above,()=>Ready(store) &&
                ReferenceEquals(NMerchantRoom.Instance,store) && ReferenceEquals(store.Inventory,shelf) && shelf.IsOpen==opened);
        }
        if (c.Kind == ActionKind.Buy && NMerchantRoom.Instance is { } shop && OnScreen(frame, "shop", shop)
            && shop.Inventory is { IsOpen: true } inventory)
            return Match(inventory.GetAllSlots(), s => s.Entry is { IsStocked: true, EnoughGold: true } e &&
                ReferenceEquals(LiveShop.EntryObject(e), c.A), Side.Above, s => s.Hitbox);
        return null;
    }

    private static Anchor? ResolveCreature(Choice c)
    {
        if (c.B is not Creature creature || NCombatRoom.Instance is not { } room) return null;
        return Match(room.CreatureNodes, n => ReferenceEquals(n.Entity, creature) && creature.IsAlive &&
            !n.IsPlayingDeathAnimation, Side.Above, n => n.Hitbox);
    }

    // GetGlobalTransformWithCanvas includes any native camera and CanvasLayer transforms.
    // Intersect scroll/clipping ancestors before choosing an edge. Do not pin off-screen
    // objects to a viewport boundary, which could point at a different visible option.
    private static Rect2 Bounds(Control c) => c.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, c.Size);

    private bool Place(Node2D glyph, Anchor anchor, Rect2 viewport, Rect2 covered)
    {
        var c = anchor.Node;
        if (!Ready(c) || !anchor.Matches() || c.GetViewport() != tree.Root) return false;
        var box = Bounds(c).Intersection(viewport);
        for (var parent = c.GetParent(); parent != null && parent is not CanvasLayer; parent = parent.GetParent())
            if (parent is Control { ClipContents: true } clip) box = box.Intersection(Bounds(clip));
        if (!TryPosition(box, anchor.Side, viewport, covered, out var transform)) return false;
        glyph.Transform = root.GetGlobalTransformWithCanvas().AffineInverse() * transform;
        return true;
    }

    internal static bool TryPosition(Rect2 box, Side preference, Rect2 viewport, Rect2 covered,
        out Transform2D transform)
    {
        transform = Transform2D.Identity;
        box = box.Intersection(viewport);
        if (!box.HasArea() || box.Size.X < 4 || box.Size.Y < 4) return false;
        float unit = Math.Clamp(Math.Min(viewport.Size.X / 1920f, viewport.Size.Y / 1080f), 0.72f, 2.5f);
        var center = box.GetCenter();
        for (int i = 0; i < 4; ++i)
        {
            var side = (Side)(((int)preference + i) % 4);
            Vector2 direction = side switch
            {
                Side.Left => Vector2.Right, Side.Right => Vector2.Left,
                Side.Above => Vector2.Down, _ => Vector2.Up
            };
            float extent = direction.X == 0 ? box.Size.Y / 2 : box.Size.X / 2;
            var tip = center - direction * (extent + 3 * unit);
            var area = new Rect2(tip - direction * (14 * unit) - Vector2.One * (19 * unit), Vector2.One * (38 * unit));
            if (!viewport.Encloses(area) || covered.Intersects(area)) continue;
            transform = new Transform2D(direction.Angle() - Mathf.Pi / 2, tip).ScaledLocal(Vector2.One * unit);
            return true;
        }
        return false;
    }

    internal static Choice? RecommendedChoice(LiveFrame? frame, DecisionGate.Display? display, bool visible)
    {
        if (!visible || frame is null || display is not { } d ||
            d.StateId != frame.ControlId || d.Count != frame.Decision.Choices.Count ||
            (uint)d.Recommended >= (uint)d.Count) return null;
        var selected = frame.Decision.Choices[d.Recommended];
        if (frame.UiOnly && !(d.Count == 1 && selected.Kind == ActionKind.Leave &&
            (selected.A is EventOption { IsProceed: true } ||
             frame.UiIdentity.StartsWith("combat-proceed:", StringComparison.Ordinal) ||
             frame.UiIdentity.StartsWith("tutorial:", StringComparison.Ordinal) ||
             frame.UiIdentity.StartsWith("shop:", StringComparison.Ordinal)))) return null;
        return selected;
    }

    public void Update(LiveFrame? frame, DecisionGate.Display? display, bool visible)
    {
        if (disposed) return;
        try
        {
            var selected = RecommendedChoice(frame, display, visible);
            if (frame is null || selected is null || !GodotObject.IsInstanceValid(root) || !root.IsInsideTree() ||
                !RunManager.Instance.IsInProgress || RunManager.Instance.IsPaused || RunManager.Instance.IsCleaningUp)
            { Hide(); return; }
            if (NModalContainer.Instance?.OpenModal is { } modal &&
                (modal is not NFtue prompt || !OnScreen(frame, "tutorial", prompt)))
            { Hide(); return; }
            if (!ReferenceEquals(tracked, frame) || !ReferenceEquals(choice, selected))
            {
                tracked = frame;
                choice = selected;
                primary = Resolve(frame, selected);
                secondary = ResolveCreature(selected);
            }
            if (primary is null) { root.Visible = false; return; }
            var overlay = NOverlayStack.Instance?.Peek() as Control;
            if ((NMapScreen.Instance?.IsOpen == true) != (frame.Decision.Kind == DecisionKind.Map) ||
                (frame.UiIdentity.StartsWith("reward:", StringComparison.Ordinal) &&
                    (overlay is null || !OnScreen(frame, "reward", overlay))) ||
                (frame.UiIdentity.StartsWith("relic-selection:", StringComparison.Ordinal) &&
                    (overlay is null || !OnScreen(frame, "relic-selection", overlay))) ||
                (frame.Decision.Kind == DecisionKind.CardSelect &&
                    ((overlay ?? NPlayerHand.Instance) is not { } source || !OnScreen(frame, "selection", source))) ||
                (frame.Decision.Kind is DecisionKind.Combat or DecisionKind.RestSite or DecisionKind.Shop or DecisionKind.Event &&
                    (NOverlayStack.Instance?.Peek() is not null || RunManager.Instance.IsChangingRooms)) ||
                (frame.Decision.Kind == DecisionKind.Combat && (!CombatManager.Instance.IsInProgress ||
                    CombatManager.Instance.PlayerActionsDisabled || NPlayerHand.Instance is not { InCardPlay: false, CurrentMode: NPlayerHand.Mode.Play })))
            { Hide(); return; }
            var viewport = tree.Root.GetVisibleRect();
            if (panel is null && root.GetParent() is CanvasLayer layer)
                panel = layer.GetChildren().OfType<PanelContainer>().FirstOrDefault();
            Rect2 covered = Ready(panel) ? Bounds(panel!).Grow(3) : default;
            pick.Visible = Place(pick, primary, viewport, covered);
            target.Visible = pick.Visible && secondary != null && Place(target, secondary, viewport, covered);
            root.Visible = pick.Visible;
        }
        catch (Exception)
        {
            // A native screen may disappear between observations. Rendering must
            // never prevent a pause, recommendation or the game's own dispatch.
            Hide();
        }
    }

    public void Hide()
    {
        tracked = null;
        choice = null;
        primary = secondary = null;
        if (GodotObject.IsInstanceValid(root)) root.Visible = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Hide();
        panel = null;
        Node node = ownedLayer is null ? root : ownedLayer;
        if (GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion()) node.QueueFree();
    }
}
