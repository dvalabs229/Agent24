namespace Agent24.Services;

// Convertit les heures stockées en UTC vers le fuseau du commerçant (clé FuseauHoraire de appsettings.json,
// par exemple "Africa/Lagos"). À l'affichage seulement : la base reste en UTC.
public class ConvertisseurHeure
{
    private readonly TimeZoneInfo _fuseau;

    public ConvertisseurHeure(IConfiguration configuration, ILogger<ConvertisseurHeure> log)
    {
        var id = configuration["FuseauHoraire"];
        if (string.IsNullOrWhiteSpace(id)) id = "UTC";

        try
        {
            _fuseau = TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException || ex is InvalidTimeZoneException)
        {
            // Une faute de frappe ne doit pas casser les pages : on affiche en UTC et on le signale.
            log.LogWarning(ex, "Fuseau horaire {Fuseau} introuvable (clé FuseauHoraire) : affichage en UTC.", id);
            _fuseau = TimeZoneInfo.Utc;
        }
    }

    // EF relit les dates SQLite avec Kind = Unspecified : on précise qu'elles sont en UTC avant de convertir.
    public DateTime Locale(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _fuseau);
}
