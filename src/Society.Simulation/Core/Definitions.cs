namespace Society.Simulation;

/// <summary>Rain in percent of normal for the season that starts at a tick.</summary>
public delegate int RainSource(ulong seed, ulong seasonStart, WeatherRules rules);

/// <summary>
/// What a world plays by and is not saved with it. Every program that loads a save must supply the same. The game and
/// the runner always use <see cref="Standard"/>. Tests can use a smaller roster or fixed rain.
/// </summary>
public sealed record Definitions(Catalogue Catalogue, RainSource Rain)
{
    private static readonly Lazy<Definitions> Embedded = new(() => new Definitions(Catalogue.Current, KeyedRain));

    public static Definitions Standard => Embedded.Value;

    /// <summary>The weather of the season in progress at a tick.</summary>
    public Weather WeatherAt(ulong seed, ulong tick)
    {
        ulong start = SimulationCalendar.SeasonStart(tick);
        return new Weather(start, Rain(seed, start, Catalogue.Weather));
    }

    private static int KeyedRain(ulong seed, ulong seasonStart, WeatherRules rules) => rules.MinRainPercent
        + (int)KeyedRandom.Below((ulong)(rules.MaxRainPercent - rules.MinRainPercent + 1), seed, seasonStart, 0, RandomDomain.Weather, 0);
}
