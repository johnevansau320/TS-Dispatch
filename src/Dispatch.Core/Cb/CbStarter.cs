namespace Dispatch.Core.Cb;

/// <summary>Hand-written bursts so the CB has something to say on a fresh install with no API key and nothing saved yet.</summary>
public static class CbStarter
{
    static CbBurst B(string game, string band, bool rain, params (string Handle, string Text)[] lines) =>
        new(new CbTags(game, band, rain, true), lines.Select(l => new CbLine(l.Handle, l.Text)).ToList());

    static CbBurst A(string band, bool rain, params (string, string)[] l) => B("ATS", band, rain, l);
    static CbBurst E(string band, bool rain, params (string, string)[] l) => B("ETS2", band, rain, l);

    static readonly IReadOnlyList<CbBurst> Ats = new[]
    {
        A("day", false, ("Sidewinder", "Breaker one-nine, anybody got their ears on out here?"), ("Gravel Gertie", "Come on back, Sidewinder, you got Gertie."), ("Sidewinder", "Just checking I wasn't the last trucker on earth. Ten-four.")),
        A("day", false, ("Lone Coyote", "How's the chicken coop looking up ahead, eastbound?"), ("Big Biscuit", "Lights are off and the door's shut, hammer on down.")),
        A("night", false, ("Night Crawler", "Quiet night on the big slab, ain't it?"), ("Moonpie", "Just me, you and about a thousand stars, driver."), ("Night Crawler", "And a coffee that tastes like motor oil.")),
        A("night", false, ("Rattlesnake", "Westbound, you got a bear taking pictures in the median a few yardsticks up."), ("Dutch Oven", "Appreciate it, Rattlesnake. Easing off the pedal.")),
        A("morning", false, ("Early Bird", "Morning, one-nine. Sun's coming up pretty over the desert."), ("Tumbleweed", "Morning back at you. Best part of the job right there.")),
        A("morning", false, ("Buckshot", "Anybody know if the truck stop at the next exit does a decent breakfast?"), ("Hot Sauce", "Biscuits and gravy'll fix you right up, Buckshot."), ("Buckshot", "Ten-four, that's where I'm headed then.")),
        A("evening", false, ("Cactus Jack", "Getting dark early. Time to find a parking spot before they fill up."), ("Road Runner", "Lot at the next rest area was half full an hour ago, good luck.")),
        A("evening", false, ("Slow Poke", "Careful coming round me, I'm heavy and dragging up this grade."), ("Silver Bullet", "Plenty of room, Slow Poke, I'll take the hammer lane.")),
        A("day", true, ("Wet Willie", "Rain's coming down sideways out here, keep it slow, drivers."), ("Mud Flap", "Four-wheelers still doing eighty in it too."), ("Wet Willie", "Some folks gotta learn the hard way.")),
        A("night", true, ("Thunder Road", "Can't see past my own hood in this rain."), ("Old Timer", "Back it down and keep your lights on, it'll pass.")),
        A("day", false, ("Dusty Boots", "Got a big alligator laying in the right lane a ways up."), ("Pecos", "Ten-four, I'll steer clear of it. Thanks for the heads up.")),
        A("day", false, ("Hound Dog", "What're you hauling today, Pecos?"), ("Pecos", "Frozen pizzas, enough to feed a whole town."), ("Hound Dog", "Now I'm hungry. Thanks a lot.")),
        A("evening", false, ("Big Tex", "Watch your back door, there's a county mountie sitting on the on-ramp back there."), ("Blue Moon", "Copy that, Big Tex. Keeping it legal.")),
        A("day", false, ("Lucky Strike", "Anybody heard how the ball game went last night?"), ("Two Step", "Home team lost again, don't ask."), ("Lucky Strike", "Figures. Ten-four.")),
        A("night", false, ("Graveyard Shift", "Three in the morning and wide awake. Who else is out here?"), ("Owl Eyes", "You got Owl Eyes, just rolling along."), ("Graveyard Shift", "Good to hear a voice, driver.")),
        A("morning", false, ("Sunny Side", "Bear in the air between the next couple of yardsticks, they're timing folks."), ("Cowpoke", "Appreciate the warning, back to the double nickel for me.")),
        A("day", false, ("Rusty Nail", "Driver in that flatbed, your tarp strap's flapping on the back."), ("Iron Horse", "Ten-four, I'll check it at the next pull-off. Thanks.")),
        A("evening", false, ("Desert Rat", "Sunset over the mesa tonight, wish you all could see it."), ("Pony Express", "I'm looking at it too, Desert Rat. Not bad at all.")),
        A("day", true, ("Drip Pan", "Road's slick as glass coming down this hill."), ("Snowbird", "Gear down and take it easy, she'll get you if you rush.")),
        A("morning", false, ("Gearjammer", "Scale house is open and they're pulling everybody in."), ("Six Gun", "Ten-four, guess I'm getting weighed then."), ("Gearjammer", "Hope you're legal, driver.")),
    };

    static readonly IReadOnlyList<CbBurst> Ets2 = new[]
    {
        E("day", false, ("Dutchman", "Afternoon, channel. Anyone else stuck behind the caravan near the border?"), ("Polish Pete", "Two of them here. Holiday season, my friend.")),
        E("day", false, ("Viking", "Toll gate ahead has only one lane open for lorries."), ("Bavarian", "Typical. Time for a coffee in the cab then.")),
        E("night", false, ("Night Owl", "Quiet roads tonight. Just me and the motorway lights."), ("Frenchie", "And me, somewhere near Lyon. Bonsoir."), ("Night Owl", "Bonsoir to you too. Safe driving.")),
        E("night", false, ("Brummie", "Anyone know if the lorry park at the next services is full?"), ("Swede", "It was packed an hour ago. Try the one after."), ("Brummie", "Cheers, mate.")),
        E("morning", false, ("Early Riser", "Morning all. Frost on the windscreen today."), ("Czech Mate", "Good morning. Heater on full in this cab.")),
        E("morning", false, ("Kiwi", "Ferry at Calais running about thirty minutes late."), ("Geordie", "Thanks for that. More time for a bacon roll.")),
        E("evening", false, ("Tacho Tom", "Forty minutes left on the tacho and nowhere to park."), ("Spaniard", "There is a small parking two exits ahead, usually some space.")),
        E("evening", false, ("Belgian Waffle", "Weekend ban starts in a few hours, everyone finding a spot?"), ("Austrian", "Already parked. Sausages on the stove.")),
        E("day", true, ("Scotsman", "Rain again. Who'd have guessed."), ("Italian Job", "Here also. The wipers have not stopped since Milano."), ("Scotsman", "Welcome to my whole life, pal.")),
        E("night", true, ("Hamburger", "Spray from the lorries ahead is terrible in this rain."), ("Danish Blue", "Leave a bigger gap, it's not worth it.")),
        E("day", false, ("Portuguese Man", "Long queue at the border again, all lorries in the right lane."), ("Slovak", "I have been here twenty minutes. Bring snacks.")),
        E("day", false, ("Irish Rover", "What are you carrying today, lads?"), ("Dutchman", "Tulip bulbs, of course."), ("Irish Rover", "Of course you are.")),
        E("evening", false, ("Lancashire Lass", "Police checking tachographs at the next lay-by."), ("Hungarian", "Thank you, all my papers are in order. I hope.")),
        E("day", false, ("Finnish Line", "Roadworks for the next ten kilometres, single lane."), ("Lux", "As always on this stretch. Patience, friends.")),
        E("night", false, ("Graveyard Gary", "Half two in the morning. Anyone else awake out there?"), ("Romanian", "Yes, here. Driving home after two weeks away."), ("Graveyard Gary", "Nearly there then. Good on you.")),
        E("morning", false, ("Cornish Pasty", "Lovely sunrise over the hills this morning."), ("Swiss Roll", "Same here by the lake. Worth the early start.")),
        E("day", false, ("Lithuanian", "Driver in the blue curtainsider, your side curtain is loose at the back."), ("Welsh Dragon", "Diolch, I'll check it at the next stop.")),
        E("evening", false, ("Croatian", "Coffee machine at this services is broken again."), ("Yorkshire Tea", "That's a proper tragedy, that is.")),
        E("day", true, ("Norwegian Wood", "Mountain road is very slippery in the wet, take care."), ("Bulgarian", "Thank you. Low gear all the way down.")),
        E("morning", false, ("Essex Boy", "Motorway's clear all the way to the tunnel, smooth run."), ("Parisian", "Very good, maybe I make the early train today."), ("Essex Boy", "Go on then, put your foot down. Legally.")),
    };

    public static IReadOnlyList<CbBurst> For(string game) => game == "ETS2" ? Ets2 : game == "ATS" ? Ats : Array.Empty<CbBurst>();
}
