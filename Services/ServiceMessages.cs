using Agent24.Data;
using Agent24.Models;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Services;

public class ServiceMessages : IServiceMessages
{
    // Un seul enregistrement à la fois : évite deux conversations créées en double quand un client
    // envoie deux messages presque en même temps (l'application tourne en un seul exemplaire).
    private static readonly SemaphoreSlim Verrou = new(1, 1);

    private readonly AppDbContext _db;

    public ServiceMessages(AppDbContext db)
    {
        _db = db;
    }

    public async Task<Message?> EnregistrerEntrantAsync(
        string numeroClient, string? nomClient, string idExterne, string texte, DateTime dateMessage,
        CancellationToken ct = default)
    {
        // Un nom vide équivaut à "pas de nom" : il ne doit jamais effacer un nom déjà connu.
        nomClient = string.IsNullOrWhiteSpace(nomClient) ? null : nomClient.Trim();

        await Verrou.WaitAsync(ct);
        try
        {
            // 1. Doublon déjà connu ?
            if (await _db.Messages.AnyAsync(m => m.IdExterne == idExterne, ct))
                return null;

            // 2. Conversation du client pour l'unique commerce (créé au démarrage de l'application).
            var commerce = await _db.Commerces.OrderBy(c => c.Id).FirstAsync(ct);

            var conversation = await _db.Conversations.FirstOrDefaultAsync(
                c => c.CommerceId == commerce.Id && c.NumeroClient == numeroClient, ct);

            if (conversation is null)
            {
                conversation = new Conversation
                {
                    CommerceId = commerce.Id,
                    NumeroClient = numeroClient,
                    NomClient = nomClient,
                    DateDernierMessage = dateMessage
                };
                _db.Conversations.Add(conversation);
            }
            else
            {
                if (dateMessage > conversation.DateDernierMessage)
                    conversation.DateDernierMessage = dateMessage;

                // Le client a pu changer son nom WhatsApp : on garde le plus récent.
                if (nomClient is not null && conversation.NomClient != nomClient)
                    conversation.NomClient = nomClient;
            }

            // 3. Message : conversation et message sont enregistrés ensemble, ou pas du tout.
            var message = new Message
            {
                Conversation = conversation,
                IdExterne = idExterne,
                Sens = SensMessage.Entrant,
                Texte = texte,
                DateMessage = dateMessage,
                Traite = false
            };
            _db.Messages.Add(message);

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Violation de l'index unique ? Alors une autre requête a enregistré ce message
                // entre-temps : c'est un doublon. Sinon, c'est une vraie erreur : on la relance.
                _db.ChangeTracker.Clear();
                if (await _db.Messages.AnyAsync(m => m.IdExterne == idExterne, ct))
                    return null;
                throw;
            }

            return message;
        }
        finally
        {
            Verrou.Release();
        }
    }
}
