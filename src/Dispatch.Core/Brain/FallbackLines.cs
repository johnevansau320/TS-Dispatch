using System.Text.RegularExpressions;
using Dispatch.Core.Events;

namespace Dispatch.Core.Brain;

/// <summary>Built-in lines used when the AI does not answer. Templates use {key} from the event facts;
/// a template is only eligible when every key it names is present, so each kind keeps fact-free variants.</summary>
public static class FallbackLines
{
    static readonly Regex Token = new(@"\{(\w+)\}", RegexOptions.Compiled);

    static readonly Dictionary<EventKind, string[]> Templates = new()
    {
        [EventKind.JobTaken] = new[]
        {
            "Got you down for {cargo} to {to}. Good luck out there.",
            "Job's booked for you, {cargo} heading to {to}. Take it steady.",
            "That job is yours. Let me know when you're loaded.",
            "Job confirmed on my board. Safe driving.",
            "Got it logged. Call in if anything changes.",
        },
        [EventKind.Loaded] = new[]
        {
            "I see you're loaded with {cargo}. Safe trip to {to}.",
            "Loaded up, good. Head for {to} when you're ready.",
            "I show you loaded and rolling. Safe trip.",
            "Trailer's on, looks good from here. Take care out there.",
            "You're hooked up. Call me if you need anything.",
        },
        [EventKind.RunningTight] = new[]
        {
            "You're running tight, about {margin} to spare. Keep it moving, but keep it safe.",
            "Looks tight on the deadline, only {margin} of margin. Watch the clock.",
            "That deadline is getting tight. Keep an eye on it.",
            "Time is tight on this one. Do what you can, safely.",
            "Margin is getting thin on the deadline. Keep it rolling.",
        },
        [EventKind.RunningLate] = new[]
        {
            "I make you about {late_by} behind the deadline. Keep going, safely.",
            "You're running late, roughly {late_by}. Just get there safe.",
            "Looks like that deadline's gone. Don't rush, just get it there.",
            "You're past the deadline on this one. Keep going and get it delivered.",
            "Running behind on this load. Drive safe, we'll sort the rest.",
        },
        [EventKind.Damage] = new[]
        {
            "I see the trailer's taken some damage, up to {trailer_wear} wear. Ease off a little.",
            "Trailer wear's showing {trailer_wear} on my board. Take care.",
            "Showing damage on the trailer. Watch the road and take it easy.",
            "Picking up some trailer damage. Ease off a touch.",
            "Trailer wear just went up on my board. Easy does it.",
        },
        [EventKind.LowFuel] = new[]
        {
            "Fuel's down to {fuel_pct}, about {range} left. Find a station soon.",
            "You're at {fuel_pct} fuel. Time to stop for diesel.",
            "Fuel's running low. Don't push your luck, get some diesel.",
            "Your tank's getting low. Plan a fuel stop.",
            "Showing low fuel on my board. Top up when you can.",
        },
        [EventKind.NearlyThere] = new[]
        {
            "You're about {distance} out from {to}. Nearly there.",
            "Almost at the drop, about {distance} to go. Nice work.",
            "You're close to the destination now. Nearly there.",
            "Almost there. Take it easy on the approach.",
            "Looks like you're nearly at the drop. Good driving.",
        },
        [EventKind.Delivered] = new[]
        {
            "{cargo} delivered to {to}, {revenue} for the run. Nice work.",
            "Delivery's in, you earned {revenue}. Well done.",
            "Load delivered and signed off. Good job out there.",
            "That's the delivery done. Nice driving.",
            "Delivered, all checked in. Let me know when you want the next one.",
        },
        [EventKind.Cancelled] = new[]
        {
            "That job's been cancelled, with a {penalty} penalty. Shake it off.",
            "Job cancelled, penalty of {penalty}. On to the next one.",
            "Job's been cancelled on my board. Let me know when you're ready for another.",
            "Showing that job as cancelled. It happens, we'll move on.",
            "Cancelled, noted. Call in when you're ready.",
        },
        [EventKind.Fined] = new[]
        {
            "You've been fined {fine} for {offence}. Watch it out there.",
            "I see a {fine} fine. Be careful, it adds up.",
            "Got a fine showing on my board. Mind the rules.",
            "Looks like you picked up a ticket. Keep it clean from here.",
            "A fine just came through. Take it easy.",
        },
        [EventKind.Refuelled] = new[]
        {
            "Looks like you took on {litres} litres. Good, you're topped up.",
            "Refuelled, {litres} litres in. Good to go.",
            "Looks like you took on {gallons} gallons. Good, you're topped up.",
            "Refuelled, {gallons} gallons in. Good to go.",
            "Fuel stop logged. Good to go.",
            "Tank's refilled. Safe driving.",
            "Fuelled up, good. Back on the road.",
        },
        [EventKind.Ferry] = new[]
        {
            "I see you're on the ferry. Enjoy the crossing.",
            "Taking the ferry, good. Have a rest while you're aboard.",
            "Ferry crossing logged. Safe trip over.",
            "On the boat, I see. Take a breather.",
            "Ferry's underway. Catch your breath.",
        },
        [EventKind.Train] = new[]
        {
            "I see you're on the train. Enjoy the ride.",
            "Taking the train, good. Take a break while you're aboard.",
            "Train transport logged. Safe trip.",
            "On the rails, I see. Catch your breath.",
            "Train's underway. Have a breather.",
        },
        [EventKind.StoppedLong] = new[]
        {
            "You've been parked a while. Everything all right?",
            "Haven't seen you move for a bit. Anything wrong?",
            "Checking in, you've been stopped a while. All good?",
            "Still stopped, I see. Call in if you need anything.",
            "You've been standing a while. Let me know you're okay.",
        },
        [EventKind.CheckIn] = new[]
        {
            "Just checking in. How's it going out there?",
            "Routine check-in. Everything running fine?",
            "Checking on you. All good out there?",
            "Quick check-in. Let me know if you need anything.",
            "Dispatch checking in. How are you getting on?",
        },
        [EventKind.RestSoon] = new[]
        {
            "You've got a rest coming up in about {rest_in}. Plan a stop.",
            "Rest is due in {rest_in}. Find a spot soon.",
            "You'll need a rest soon. Plan somewhere to stop.",
            "Time to think about a break. Plan your stop.",
            "A rest stop is coming due. Look for a good spot.",
        },
        [EventKind.Chatter] = new[]
        {
            "Unit 14, dispatch. Call in when you're loaded, no rush.",
            "Just keeping the board tidy. Unit 22 reports a smooth run with a mixed load. Good to hear.",
            "Radio check for the fleet. Unit 9 says the roads are clear on their route. Nice to hear.",
            "Fleet update. One of our other drivers, Dave, just finished a long haul and is heading for a rest.",
            "Another driver, Sam, has just checked in on a short run. Everything's on schedule for them.",
        },
    };

    static readonly string[] DriverReplies =
    {
        "Copy that, {driver}. Noted.",
        "Copy, {driver}. Keep it safe out there.",
        "Copy that, {driver}.",
    };

    /// <summary>The reply when the AI cannot answer the driver: an acknowledgement that claims and promises nothing.</summary>
    public static string DriverReply(string driverName, Random rng) =>
        DriverReplies[rng.Next(DriverReplies.Length)].Replace("{driver}",
            string.IsNullOrWhiteSpace(driverName) ? "driver" : driverName.Trim());

    /// <summary>Said when the driver held the button but no words were understood.</summary>
    public static string SayAgain(string driverName) =>
        $"{(string.IsNullOrWhiteSpace(driverName) ? "driver" : driverName.Trim())}, dispatch. Didn't catch that, say again.";

    public static string For(DispatchEvent e, Persona p, string driverName, Random rng)
    {
        if (!Templates.TryGetValue(e.Kind, out var all)) return "";
        var values = new Dictionary<string, string>(e.Facts);
        string cur = p.Game == "ETS2" ? "€" : "$";
        foreach (var k in new[] { "revenue", "penalty", "fine" })
            if (values.TryGetValue(k, out var v) && v.Length > 0) values[k] = cur + v.TrimStart('$', '€');
        if (values.TryGetValue("gallons", out var gal) && !string.IsNullOrWhiteSpace(gal)) values.Remove("litres");   // miles: gallons only

        var usable = all.Where(t => Token.Matches(t).All(m =>
            values.TryGetValue(m.Groups[1].Value, out var v) && !string.IsNullOrWhiteSpace(v))).ToArray();
        if (usable.Length == 0) return "";

        var line = Token.Replace(usable[rng.Next(usable.Length)], m => values[m.Groups[1].Value]);
        var driver = string.IsNullOrWhiteSpace(driverName) ? "driver" : driverName.Trim();
        return $"{driver}, dispatch. {line}";
    }
}
