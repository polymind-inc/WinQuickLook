using System;
using System.Collections.Generic;
using System.Linq;

namespace IslandGuide;

public record Crossing(string From, string To, TimeOnly Departure, TimeSpan Duration)
{
    public TimeOnly Arrival => Departure.Add(Duration);
}

public static class FerrySchedule
{
    private static readonly Crossing[] Crossings =
    [
        new("Onomichi", "Mukaishima", new TimeOnly(8, 15), TimeSpan.FromMinutes(5)),
        new("Onomichi", "Setoda",     new TimeOnly(9, 30), TimeSpan.FromMinutes(40)),
        new("Setoda",   "Mihara",     new TimeOnly(10, 45), TimeSpan.FromMinutes(30)),
        new("Setoda",   "Onomichi",   new TimeOnly(15, 10), TimeSpan.FromMinutes(40))
    ];

    // Find the next departures from a port on the same day.
    public static IEnumerable<Crossing> Departures(string port, TimeOnly after) =>
        Crossings.Where(route => route.From == port && route.Departure >= after)
                 .OrderBy(route => route.Departure);

    public static void PrintDepartures(string port, TimeOnly after)
    {
        foreach (var route in Departures(port, after))
        {
            Console.WriteLine($"{route.Departure:HH:mm}  {route.To}  (arrives at {route.Arrival:HH:mm})");
        }
    }
}
