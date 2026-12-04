using Agent24.Data;
using Agent24.Models;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Services;

public class TraitementMessagesService : BackgroundService
{
    private const int MaxEssais = 3;
    private static readonly TimeSpan DelaiNouvelEssai = TimeSpan.FromSeconds(5);

    // Prompt minimal pour l'instant (la fiche du commerce viendra plus tard).
    private const string PromptSysteme =
        "Tu es un assistant commercial sur WhatsApp. Réponds brièvement, dans la langue du client.";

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
            // La file est en mémoire : au démarrage, on y remet ce qui n'a pas été traité.
            await ReenfilerNonTraitesAsync(stoppingToken);

            await foreach (var idMessage in _file.LireAsync(stoppingToken))
            {
                try
                {
                    await TraiterAsync(idMessage, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Une erreur sur un message ne doit jamais arrêter le service.
                    await GererEchecAsync(idMessage, ex, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Arrêt normal de l'application.
        }
    }

    // Du plus ancien au plus récent, pour que les réponses partent dans l'ordre des questions.
    private async Task ReenfilerNonTraitesAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var ids = await db.Messages
                .Where(m => m.Sens == SensMessage.Entrant && !m.Traite)
                .OrderBy(m => m.DateMessage).ThenBy(m => m.Id)
                .Select(m => m.Id)
                .ToListAsync(ct);

            foreach (var id in ids) _file.Enfiler(id);

            _log.LogInformation("{Nombre} message(s) non traité(s) ré-enfilé(s) au démarrage", ids.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Impossible de ré-enfiler les messages non traités au démarrage");
        }
    }

    private async Task TraiterAsync(int idMessage, CancellationToken ct)
    {
        // Un scope par message : le DbContext est "scoped", il ne doit pas vivre plus longtemps.
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var messagerie = scope.ServiceProvider.GetRequiredService<IMessagerie>();
        var llm = scope.ServiceProvider.GetRequiredService<IFournisseurLlm>();

        var message = await db.Messages
            .Include(m => m.Conversation)
            .FirstOrDefaultAsync(m => m.Id == idMessage, ct);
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

        // Réponse du LLM, avec pour l'instant uniquement le message courant.
        // Si le LLM ou l'envoi échoue, l'exception remonte : c'est le mécanisme de nouvel essai qui prend le relais.
        var conversation = message.Conversation;
        var texteReponse = await llm.RepondreAsync(PromptSysteme, new[] { new MessageLlm("user", message.Texte) }, ct);
        var idEnvoi = await messagerie.EnvoyerTexteAsync(conversation.NumeroClient, texteReponse, ct);

        // Le message sortant, la conversation et le message entrant sont enregistrés ensemble.
        var maintenant = DateTime.UtcNow;
        db.Messages.Add(new Message
        {
            ConversationId = conversation.Id,
            IdExterne = idEnvoi,
            Sens = SensMessage.Sortant,
            Texte = texteReponse,
            DateMessage = maintenant,
            Traite = true
        });
        conversation.DateDernierMessage = maintenant;
        message.Traite = true;
        await db.SaveChangesAsync(ct);

        _log.LogInformation("Message {Id} traité : réponse envoyée à {Client}", message.Id, conversation.NumeroClient);
    }

    // Échec : on compte l'essai, puis on réessaie dans quelques secondes ou on abandonne.
    // Cette méthode ne lance jamais d'exception (sauf l'annulation à l'arrêt).
    private async Task GererEchecAsync(int idMessage, Exception erreur, CancellationToken ct)
    {
        try
        {
            // Nouveau scope : celui du traitement raté peut être dans un état douteux.
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == idMessage, ct);
            if (message is null)
            {
                _log.LogError(erreur, "Erreur sur le message {Id}, introuvable en base", idMessage);
                return;
            }

            message.NombreEssais++;

            if (message.NombreEssais < MaxEssais)
            {
                await db.SaveChangesAsync(ct);
                _log.LogWarning(erreur, "Échec du message {Id} (essai {Essai}/{Max}) : nouvel essai dans {Secondes} s",
                    idMessage, message.NombreEssais, MaxEssais, DelaiNouvelEssai.TotalSeconds);

                // Sans attendre : la lecture des autres messages continue pendant le délai.
                _ = ReenfilerApresDelaiAsync(idMessage, ct);
            }
            else
            {
                message.Traite = true; // on ne le retentera plus
                await db.SaveChangesAsync(ct);
                _log.LogError(erreur, "Message {Id} abandonné après {Max} essais", idMessage, MaxEssais);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Si même ça échoue (base inaccessible ?), le message reste non traité :
            // il sera ré-enfilé au prochain démarrage.
            _log.LogError(ex, "Impossible d'enregistrer l'échec du message {Id} (erreur d'origine : {Erreur})",
                idMessage, erreur.Message);
        }
    }

    private async Task ReenfilerApresDelaiAsync(int idMessage, CancellationToken ct)
    {
        try
        {
            await Task.Delay(DelaiNouvelEssai, ct);
            _file.Enfiler(idMessage);
        }
        catch (OperationCanceledException)
        {
            // Arrêt pendant l'attente : le message est encore non traité en base,
            // il sera ré-enfilé au prochain démarrage.
        }
    }
}
