using System.Diagnostics;
using Agent24.Data;
using Agent24.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Agent24.Services;

// Traite un lot : tous les messages entrants non traités d'une conversation, avec UN appel au LLM et UNE réponse.
// Enregistré en singleton ; chaque lot utilise son propre scope (le DbContext est "scoped").
public class TraitementLot
{
    private const int MaxEssais = 3;
    private static readonly TimeSpan DelaiNouvelEssai = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopes;
    private readonly FileMessages _file;
    private readonly StockageMedias _medias;
    private readonly TranscriptionOptions _transcription;
    private readonly LlmOptions _llmOptions;
    private readonly IConfiguration _config;
    private readonly NotificateurConversations _notificateur;
    private readonly ILogger<TraitementLot> _log;
    private readonly SemaphoreSlim _appelsLlm; // limite les appels simultanés au LLM

    public TraitementLot(
        IServiceScopeFactory scopes, FileMessages file, StockageMedias medias, IOptions<LlmOptions> llmOptions,
        IOptions<TranscriptionOptions> transcription, IConfiguration config,
        NotificateurConversations notificateur, ILogger<TraitementLot> log)
    {
        _scopes = scopes;
        _file = file;
        _medias = medias;
        _transcription = transcription.Value;
        _llmOptions = llmOptions.Value;
        _config = config;
        _notificateur = notificateur;
        _log = log;
        _appelsLlm = new SemaphoreSlim(Math.Max(1, config.GetValue("Rafales:AppelsLlmSimultanes", 4)));
    }

    // Charge et traite le lot de la conversation. Retourne true si un nouvel essai est planifié après un échec.
    // Ne lance pas d'exception (sauf l'annulation à l'arrêt).
    public async Task<bool> TraiterAsync(int conversationId, CancellationToken ct)
    {
        var idsLot = new List<int>();
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var conversation = await db.Conversations
                .Include(c => c.Commerce)
                .FirstOrDefaultAsync(c => c.Id == conversationId, ct);
            if (conversation is null)
            {
                _log.LogWarning("Conversation {Id} introuvable en base : ignorée", conversationId);
                return false;
            }

            // Le lot : messages entrants non traités, du plus ancien au plus récent.
            // Les vocaux y entrent (transcrits en préparant le lot) ; l'image n'y entre pas tant que l'étape 5 n'est pas faite.
            var lot = await db.Messages
                .Where(m => m.ConversationId == conversationId
                    && m.Sens == SensMessage.Entrant
                    && !m.Traite
                    && (m.TypeContenu == TypeContenu.Texte || m.TypeContenu == TypeContenu.NonSupporte || m.TypeContenu == TypeContenu.Vocal))
                .OrderBy(m => m.Id)
                .ToListAsync(ct);
            if (lot.Count == 0) return false;

            idsLot = lot.Select(m => m.Id).ToList();
            await TraiterLotAsync(scope, db, conversation, lot, ct);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await GererEchecAsync(conversationId, idsLot, ex, ct);
        }
    }

    private async Task TraiterLotAsync(IServiceScope scope, AppDbContext db, Conversation conversation, List<Message> lot, CancellationToken ct)
    {
        var commerce = conversation.Commerce;

        // Conversation en mode Humain : le commerçant répond lui-même. Les messages restent enregistrés,
        // mais l'agent n'appelle pas le LLM et ne répond pas.
        if (conversation.Mode == ModeConversation.Humain)
        {
            MarquerTraites(lot);
            await db.SaveChangesAsync(ct);
            _log.LogInformation("Lot de {Nombre} message(s) : conversation {ConversationId} en mode Humain, l'agent ne répond pas",
                lot.Count, conversation.Id);
            return;
        }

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
            // Étape 1 : préparer le lot. Étape 2 : répondre.
            // Si le LLM ou l'envoi échoue, l'exception remonte : c'est le mécanisme de nouvel essai qui prend le relais.
            var historique = await PreparerLotAsync(scope, db, conversation, lot, ct);
            var prompt = ConstructeurPrompt.Construire(commerce);

            // Pour surveiller le coût : on journalise des tailles, jamais le contenu des messages.
            _log.LogInformation(
                "Appel LLM pour un lot de {Nombre} message(s) : prompt de {CaracteresPrompt} caractères, {NombreMessages} message(s) envoyé(s) ({CaracteresMessages} caractères)",
                lot.Count, prompt.Length, historique.Count, historique.Sum(m => m.Texte.Length));

            var llm = scope.ServiceProvider.GetRequiredService<IFournisseurLlm>();
            string reponse;
            await _appelsLlm.WaitAsync(ct);
            try
            {
                reponse = await llm.RepondreAsync(prompt, historique, ct);
            }
            finally
            {
                _appelsLlm.Release();
            }

            if (string.IsNullOrWhiteSpace(reponse))
                raisonAttente = "réponse impossible";
            else if (reponse.Contains("[RESPONSABLE]", StringComparison.OrdinalIgnoreCase))
                raisonAttente = "demande de responsable"; // tout le texte du LLM est jeté
            else
                texteReponse = reponse;
        }

        var messagerie = scope.ServiceProvider.GetRequiredService<IMessagerie>();
        await RepondreAsync(messagerie, db, conversation, lot, raisonAttente, texteReponse, ct);
    }

    // Préparation du lot : transcription des vocaux (l'étape 5 y ajoutera les images), puis historique pour le LLM.
    // Retourne l'historique envoyé au LLM, du plus ancien au plus récent, jusqu'au dernier message du lot inclus.
    private async Task<List<MessageLlm>> PreparerLotAsync(IServiceScope scope, AppDbContext db, Conversation conversation, List<Message> lot, CancellationToken ct)
    {
        // Un vocal déjà transcrit (Texte rempli) n'est jamais retranscrit ; un vocal trop long n'est pas écouté.
        var aTranscrire = lot
            .Where(m => m.TypeContenu == TypeContenu.Vocal && string.IsNullOrWhiteSpace(m.Texte) && !EstTropLong(m.DureeSecondes))
            .ToList();

        if (aTranscrire.Count > 0)
        {
            var transcripteur = scope.ServiceProvider.GetRequiredService<ITranscripteur>();
            foreach (var vocal in aTranscrire)
            {
                var texte = await TranscrireVocalAsync(transcripteur, vocal, ct);
                if (texte is null || !ContientDuTexte(texte)) continue; // inaudible : Texte reste vide

                vocal.Texte = texte;
                await db.SaveChangesAsync(ct);
                // Le commerçant voit la transcription apparaître.
                await _notificateur.ConversationMiseAJourAsync(conversation.CommerceId, conversation.Id);
            }
        }

        return await ChargerHistoriqueAsync(db, conversation.Id, lot.Max(m => m.Id), ct);
    }

    // Transcrit un vocal : un second essai immédiat si l'appel échoue. Retourne null si le vocal reste intranscriptible
    // (fichier introuvable ou deux échecs) : il est alors traité comme inaudible, sans faire échouer le lot.
    // Journal : durée, taille, temps d'appel. Jamais le texte ni le contenu.
    private async Task<string?> TranscrireVocalAsync(ITranscripteur transcripteur, Message vocal, CancellationToken ct)
    {
        byte[] audio;
        using (var flux = _medias.Ouvrir(vocal.MediaChemin))
        {
            if (flux is null)
            {
                _log.LogWarning("Vocal {Id} : fichier introuvable, considéré comme inaudible", vocal.Id);
                return null;
            }
            using var memoire = new MemoryStream();
            await flux.CopyToAsync(memoire, ct);
            audio = memoire.ToArray();
        }

        for (var essai = 1; essai <= 2; essai++)
        {
            var chrono = Stopwatch.StartNew();
            try
            {
                var texte = await transcripteur.TranscrireAsync(audio, vocal.MediaMime ?? "audio/ogg", ct);
                _log.LogInformation("Transcription du vocal {Id} : durée {Duree} s, {Octets} octet(s), appel de {Millisecondes} ms",
                    vocal.Id, vocal.DureeSecondes?.ToString() ?? "(inconnue)", audio.Length, chrono.ElapsedMilliseconds);
                return (texte ?? "").Trim();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) // un délai dépassé n'est pas un arrêt de l'application
            {
                _log.LogWarning("Transcription du vocal {Id} impossible (essai {Essai}/2, {Millisecondes} ms) : {Erreur}",
                    vocal.Id, essai, chrono.ElapsedMilliseconds, ex.Message);
            }
        }

        return null;
    }

    private bool EstTropLong(int? dureeSecondes) => dureeSecondes > _transcription.DureeMaxSecondes;

    // Une transcription faite seulement de ponctuation ou d'espaces compte comme « inaudible ».
    private static bool ContientDuTexte(string? texte) => texte is not null && texte.Any(char.IsLetterOrDigit);

    // Texte d'un vocal tel que le LLM le reçoit (construit à la volée, jamais stocké).
    private string TexteVocalPourLlm(string? transcription, int? dureeSecondes)
    {
        if (EstTropLong(dureeSecondes)) return "[Message vocal trop long, non écouté]";
        if (!ContientDuTexte(transcription)) return "[Message vocal inaudible, la transcription a échoué ou est vide]";
        return "[Message vocal, transcription automatique] " + transcription!.Trim();
    }

    // Envoi de la réponse (ou du message d'attente), enregistrement du message sortant, marquage du lot, notification.
    private async Task RepondreAsync(
        IMessagerie messagerie, AppDbContext db, Conversation conversation, List<Message> lot,
        string? raisonAttente, string? texteReponse, CancellationToken ct)
    {
        var commerce = conversation.Commerce;
        var maintenant = DateTime.UtcNow;

        if (texteReponse is not null)
        {
            var idEnvoi = await messagerie.EnvoyerTexteAsync(commerce, conversation.NumeroClient, texteReponse, ct);

            // Le message sortant, la conversation et tout le lot sont enregistrés ensemble.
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
            MarquerTraites(lot);
            await db.SaveChangesAsync(ct);

            _log.LogInformation("Lot de {Nombre} message(s) traité : réponse envoyée (conversation {ConversationId})", lot.Count, conversation.Id);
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

        MarquerTraites(lot);
        await db.SaveChangesAsync(ct);

        _log.LogInformation("Lot de {Nombre} message(s) traité : {Raison}, {Suite} (conversation {ConversationId})",
            lot.Count, raisonAttente, dejaPrevenu ? "message d'attente déjà envoyé récemment" : "message d'attente envoyé", conversation.Id);

        // La conversation est passée « À traiter » (et le message d'attente a pu partir).
        await _notificateur.ConversationMiseAJourAsync(commerce.Id, conversation.Id);
    }

    private static void MarquerTraites(IEnumerable<Message> lot)
    {
        foreach (var m in lot) m.Traite = true;
    }

    // Les derniers messages de la conversation, du plus ancien au plus récent, jusqu'au dernier message du lot inclus.
    // On s'arrête là (Id <= idDernierDuLot) : un message arrivé après sera traité dans le lot suivant.
    // L'API Anthropic exige que la liste commence par un message "user" et alterne les rôles.
    private async Task<List<MessageLlm>> ChargerHistoriqueAsync(AppDbContext db, int conversationId, int idDernierDuLot, CancellationToken ct)
    {
        var nombre = Math.Max(1, _llmOptions.NombreMessagesHistorique);

        var lignes = await db.Messages
            .Where(m => m.ConversationId == conversationId && m.Id <= idDernierDuLot)
            .OrderByDescending(m => m.Id)
            .Take(nombre)
            .Select(m => new { m.Sens, m.Texte, m.TypeContenu, m.DureeSecondes })
            .ToListAsync(ct);
        lignes.Reverse(); // du plus ancien au plus récent

        var resultat = new List<MessageLlm>();
        foreach (var ligne in lignes)
        {
            // Un vocal client est toujours annoncé comme tel ; pour les autres messages, l'API refuse un texte vide.
            var estVocal = ligne.Sens == SensMessage.Entrant && ligne.TypeContenu == TypeContenu.Vocal;
            var texte = estVocal ? TexteVocalPourLlm(ligne.Texte, ligne.DureeSecondes) : ligne.Texte;
            if (string.IsNullOrWhiteSpace(texte)) continue;

            var role = ligne.Sens == SensMessage.Entrant ? "user" : "assistant";

            // La liste doit commencer par un message "user" : on retire les "assistant" en tête.
            if (resultat.Count == 0 && role == "assistant") continue;

            // Deux messages de même rôle à la suite sont fusionnés en un seul : c'est ce qui regroupe le lot.
            if (resultat.Count > 0 && resultat[^1].Role == role)
                resultat[^1] = resultat[^1] with { Texte = resultat[^1].Texte + "\n" + texte };
            else
                resultat.Add(new MessageLlm(role, texte));
        }

        return resultat;
    }

    // Échec : on compte l'essai de chaque message du lot, puis on réessaie dans quelques secondes ou on abandonne le lot.
    // Retourne true si un nouvel essai est planifié. Ne lance jamais d'exception (sauf l'annulation à l'arrêt).
    private async Task<bool> GererEchecAsync(int conversationId, List<int> idsLot, Exception erreur, CancellationToken ct)
    {
        if (idsLot.Count == 0)
        {
            _log.LogError(erreur, "Erreur avant le chargement du lot de la conversation {ConversationId}", conversationId);
            return false;
        }

        try
        {
            // Nouveau scope : celui du traitement raté peut être dans un état douteux.
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var lot = await db.Messages.Where(m => idsLot.Contains(m.Id)).ToListAsync(ct);
            if (lot.Count == 0)
            {
                _log.LogError(erreur, "Erreur sur le lot de la conversation {ConversationId}, messages introuvables en base", conversationId);
                return false;
            }

            foreach (var m in lot) m.NombreEssais++;
            var essais = lot.Max(m => m.NombreEssais);

            if (essais < MaxEssais)
            {
                await db.SaveChangesAsync(ct);
                _log.LogWarning(erreur, "Échec du lot de {Nombre} message(s) (essai {Essai}/{Max}) : nouvel essai dans {Secondes} s",
                    lot.Count, essais, MaxEssais, DelaiNouvelEssai.TotalSeconds);

                // Sans attendre. Un seul message est remis dans la file : le planificateur reprendra tout le lot.
                _ = ReenfilerApresDelaiAsync(idsLot[0], ct);
                return true;
            }

            MarquerTraites(lot); // on ne le retentera plus
            await db.SaveChangesAsync(ct);
            _log.LogError(erreur, "Lot de {Nombre} message(s) abandonné après {Max} essais", lot.Count, MaxEssais);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Si même ça échoue (base inaccessible ?), le lot reste non traité :
            // il sera ré-enfilé au prochain démarrage.
            _log.LogError(ex, "Impossible d'enregistrer l'échec du lot de la conversation {ConversationId} (erreur d'origine : {Erreur})",
                conversationId, erreur.Message);
            return false;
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
            // Arrêt pendant l'attente : les messages sont encore non traités en base,
            // ils seront ré-enfilés au prochain démarrage.
        }
    }
}
