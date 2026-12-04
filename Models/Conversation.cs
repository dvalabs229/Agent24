namespace Agent24.Models;

public class Conversation
{
    public int Id { get; set; }

    public int CommerceId { get; set; }
    public Commerce Commerce { get; set; } = null!;

    // Identifiant WhatsApp du client (par exemple 164613496782877@lid).
    public string NumeroClient { get; set; } = "";

    public ModeConversation Mode { get; set; } = ModeConversation.Auto;
    public DateTime DateDernierMessage { get; set; } = DateTime.UtcNow;

    public List<Message> Messages { get; set; } = new();
}
