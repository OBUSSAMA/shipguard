namespace ShipGuard.Api.Features.Shipments;

public record City(string Name, string Country, double Lat, double Lon);

/// <summary>A small fixed list of cities so distances can be computed without any external service.</summary>
public static class Geo
{
    public static readonly City[] Cities =
    [
        new("Casablanca", "MA", 33.57, -7.59), new("Rabat", "MA", 34.02, -6.84), new("Marrakesh", "MA", 31.63, -8.01),
        new("Tangier", "MA", 35.76, -5.83), new("Agadir", "MA", 30.43, -9.60), new("Madrid", "ES", 40.42, -3.70),
        new("Lisbon", "PT", 38.72, -9.14), new("Paris", "FR", 48.86, 2.35), new("Milan", "IT", 45.46, 9.19),
        new("Berlin", "DE", 52.52, 13.40), new("Rotterdam", "NL", 51.92, 4.48), new("London", "GB", 51.51, -0.13),
        new("Dubai", "AE", 25.20, 55.27),
    ];

    public static City? Find(string name) => Cities.FirstOrDefault(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Great-circle distance x 1.2 (roads are longer than straight lines).</summary>
    public static double DistanceKm(City a, City b)
    {
        const double R = 6371;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(b.Lat - a.Lat); var dLon = Rad(b.Lon - a.Lon);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return Math.Round(2 * R * Math.Asin(Math.Sqrt(h)) * 1.2);
    }

    /// <summary>SYNTHETIC weather/route risk flag: about 1 day in 5 per destination, always the same for the same day.</summary>
    public static bool WeatherRisk(string destination, DateTime when) => (destination.Sum(c => c) + when.DayOfYear) % 5 == 0;
}
