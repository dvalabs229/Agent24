using Agent24.Data;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Services;

public class TraitementMessagesService : BackgroundService
{
    private readonly FileMessages _file;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<TraitementMessagesService> _log;

    public TraitementMessagesService(FileMessages file, IServiceScopeFactory scopes, ILogger<TraitementMessagesService> log)
    {
        _file = file;
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var idMessage in _file.LireAsync(stoppingToken))
            {
                try
                {
                    await TraiterAsync(idMessage, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Une erreur sur un message ne doit jamais arrêter le service.
                    _log.LogError(ex, "Erreur pendant le traitement du message {Id}", idMessage);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Arrêt normal de l'application.
        }
    }

    private async Task TraiterAsync(int idMessage, CancellationToken ct)
    {
        // Un scope par message : le DbContext est "scoped", il ne doit pas vivre plus longtemps.
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == idMessage, ct);
        if (message is null)
        {
            _log.LogWarning("Message {Id} introuvable en base : ignoré", idMessage);
            return;
        }

        if (message.Traite)
        {
            _log.LogInformation("Message {Id} déjà traité : ignoré", idMessage);
            return;
        }

        // Pour l'instant : on journalise seulement (le LLM viendra plus tard).
        _log.LogInformation("Message {Id} traité : {Texte}", message.Id, message.Texte);

        message.Traite = true;
        await db.SaveChangesAsync(ct);
    }
}
