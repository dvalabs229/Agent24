using Agent24.Data;
using Agent24.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Agent24.Services;

public class TraitementMessagesService : BackgroundService
{
    private const int MaxEssais = 3;
    private static readonly TimeSpan DelaiNouvelEssai = TimeSpan.FromSeconds(5);

    private readonly FileMessages _file;
    private readonly IServiceScopeFactory _scopes;
    private readonly LlmOptions _llmOptions;
    private readonly IConfiguration _config;
    private readonly NotificateurConversations _notificateur;
    private readonly ILogger<TraitementMessagesService> _log;

    public TraitementMessagesService(
        FileMessages file, IServiceScopeFactory scopes, IOptions<LlmOptions> llmOptions, IConfiguration config,
        NotificateurConversations notificateur, ILogger<TraitementMessagesService> log)
    {
        _notificateur = notificateur;
        _file = file;
        _scopes = scopes;
        _llmOptions = llmOptions.Value;
        _config = config;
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
                .ThenInclude(c => c.Commerce)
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

        // Conversation en mode Humain : le commerçant répond lui-même. Le message reste enregistré,
        // mais l'agent n'appelle pas le LLM et ne répond pas.
        if (message.Conversation.Mode == ModeConversation.Humain)
        {
            message.Traite = true;
            await db.SaveChangesAsync(ct);
            _log.LogInformation("Message {Id} : conversation en mode Humain, l'agent ne répond pas", message.Id);
            return;
        }

        var conversation = message.Conversation;
        var commerce = conversation.Commerce;

        // Raison pour laquelle le client reçoit le message d'attente au lieu d'une réponse de l'agent (null = réponse normale).
        string? raisonAttente = null;
        string? texteReponse = null;

        if (conversation.AttenteResponsable)
        {
            raisonAttente = "client déjà en attente du responsable";
        }
        else if (commerce.AgentEnPause)
        {
            raisonAttente = "agent en pause";
        }
        else
        {
            var quota = scope.ServiceProvider.GetRequiredService<ServiceQuota>();
            if (await quota.CompterUtilisesAsync(commerce.Id, ct) >= quota.Limite)
                raisonAttente = "quota atteint";
        }

        if (raisonAttente is null)
        {
            // Réponse du LLM : prompt du commerçant + derniers messages de la conversation (message courant inclus).
            // Si le LLM ou l'envoi échoue, l'exception remonte : c'est le mécanisme de nouvel essai qui prend le relais.
            var prompt = ConstructeurPrompt.Construire(commerce);
            var historique = await ChargerHistoriqueAsync(db, conversation.Id, message.Id, ct);

            // Pour surveiller le coût : on journalise des tailles, jamais le contenu des messages.
            _log.LogInformation(
                "Appel LLM pour le message {Id} : prompt de {CaracteresPrompt} caractères, {NombreMessages} message(s) envoyé(s) ({CaracteresMessages} caractères)",
                message.Id, prompt.Length, historique.Count, historique.Sum(m => m.Texte.Length));

            var reponse = await llm.RepondreAsync(prompt, historique, ct);

            if (string.IsNullOrWhiteSpace(reponse))
                raisonAttente = "réponse impossible";
            else if (reponse.Contains("[RESPONSABLE]", StringComparison.OrdinalIgnoreCase))
                raisonAttente = "demande de responsable"; // tout le texte du LLM est jeté
            else
                texteReponse = reponse;
        }

        var maintenant = DateTime.UtcNow;

        if (texteReponse is not null)
        {
            var idEnvoi = await messagerie.EnvoyerTexteAsync(commerce, conversation.NumeroClient, texteReponse, ct);

            // Le message sortant, la conversation et le message entrant sont enregistrés ensemble.
            db.Messages.Add(new Message
            {
                ConversationId = conversation.Id,
                IdExterne = idEnvoi,
                Sens = SensMessage.Sortant,
                Texte = texteReponse,
                DateMessage = maintenant,
                Traite = true,
                EnvoyeParCommercant = false,
                EstMessageAttente = false
            });
            conversation.DateDernierMessage = maintenant;
            message.Traite = true;
            await db.SaveChangesAsync(ct);

            _log.LogInformation("Message {Id} traité : réponse envoyée (conversation {ConversationId})", message.Id, conversation.Id);
            await _notificateur.ConversationMiseAJourAsync(commerce.Id, conversation.Id);
            return;
        }

        // Chemin « attente » : la conversation devient « À traiter », et le client reçoit le message d'attente
        // sauf s'il en a déjà reçu un depuis moins de DelaiMinimumSecondes (WhatsApp n'aime pas les textes répétés).
        conversation.AttenteResponsable = true;

        var delai = _config.GetValue("Escalade:DelaiMinimumSecondes", 60);
        var dernierAttente = await db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.EstMessageAttente)
            .OrderByDescending(m => m.DateMessage)
            .Select(m => (DateTime?)m.DateMessage)
            .FirstOrDefaultAsync(ct);

        var dejaPrevenu = delai > 0 && dernierAttente is not null && (maintenant - dernierAttente.Value).TotalSeconds < delai;
        if (!dejaPrevenu)
        {
            var texteAttente = _config["Escalade:MessageAttente"];
            if (string.IsNullOrWhiteSpace(texteAttente))
                texteAttente = "Merci pour votre message. Le responsable de la boutique vous écrira très bientôt.";

            var idEnvoi = await messagerie.EnvoyerTexteAsync(commerce, conversation.NumeroClient, texteAttente, ct);
            db.Messages.Add(new Message
            {
                ConversationId = conversation.Id,
                IdExterne = idEnvoi,
                Sens = SensMessage.Sortant,
                Texte = texteAttente,
                DateMessage = maintenant,
                Traite = true,
                EnvoyeParCommercant = false,
                EstMessageAttente = true
            });
            conversation.DateDernierMessage = maintenant;
        }

        message.Traite = true;
        await db.SaveChangesAsync(ct);

        _log.LogInformation("Message {Id} traité : {Raison}, {Suite} (conversation {ConversationId})",
            message.Id, raisonAttente, dejaPrevenu ? "message d'attente déjà envoyé récemment" : "message d'attente envoyé", conversation.Id);

        // La conversation est passée « À traiter » (et le message d'attente a pu partir).
        await _notificateur.ConversationMiseAJourAsync(commerce.Id, conversation.Id);
    }

    // Les derniers messages de la conversation, du plus ancien au plus récent, jusqu'au message courant inclus.
    // On s'arrête au message courant (Id <= idMessageCourant) : si le client a déjà envoyé un message de plus,
    // celui-ci sera traité à son tour, avec son propre appel au LLM.
    // L'API Anthropic exige que la liste commence par un message "user" et alterne les rôles.
    private async Task<List<MessageLlm>> ChargerHistoriqueAsync(AppDbContext db, int conversationId, int idMessageCourant, CancellationToken ct)
    {
        var nombre = Math.Max(1, _llmOptions.NombreMessagesHistorique);

        var lignes = await db.Messages
            .Where(m => m.ConversationId == conversationId && m.Id <= idMessageCourant)
            .OrderByDescending(m => m.Id)
            .Take(nombre)
            .Select(m => new { m.Sens, m.Texte })
            .ToListAsync(ct);
        lignes.Reverse(); // du plus ancien au plus récent

        var resultat = new List<MessageLlm>();
        foreach (var ligne in lignes)
        {
            if (string.IsNullOrWhiteSpace(ligne.Texte)) continue; // l'API refuse un texte vide

            var role = ligne.Sens == SensMessage.Entrant ? "user" : "assistant";

            // La liste doit commencer par un message "user" : on retire les "assistant" en tête.
            if (resultat.Count == 0 && role == "assistant") continue;

            // Deux messages de même rôle à la suite sont fusionnés en un seul.
            if (resultat.Count > 0 && resultat[^1].Role == role)
                resultat[^1] = resultat[^1] with { Texte = resultat[^1].Texte + "\n" + ligne.Texte };
            else
                resultat.Add(new MessageLlm(role, ligne.Texte));
        }

        return resultat;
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
