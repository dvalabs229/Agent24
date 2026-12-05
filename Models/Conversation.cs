namespace Agent24.Models;

public class Conversation
{
    public int Id { get; set; }

    public int CommerceId { get; set; }
    public Commerce Commerce { get; set; } = null!;

    // Identifiant WhatsApp du client (par exemple 164613496782877@lid).
    public string NumeroClient { get; set; } = "";

    // Nom d'affichage WhatsApp du client (PushName du webhook), quand il est connu. Sert uniquement
    // à l'affichage : ne jamais l'utiliser pour envoyer un message (voir NumeroClient).
    public string? NomClient { get; set; }

    public ModeConversation Mode { get; set; } = ModeConversation.Auto;
    public DateTime DateDernierMessage { get; set; } = DateTime.UtcNow;

    public List<Message> Messages { get; set; } = new();
}
