namespace Agent24.Models;

public class Message
{
    public int Id { get; set; }

    public int ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;

    // Identifiant du message chez WhatsApp (unique, sert à éviter les doublons).
    public string? IdExterne { get; set; }

    public SensMessage Sens { get; set; }
    public string Texte { get; set; } = "";
    public DateTime DateMessage { get; set; } = DateTime.UtcNow;

    public bool Traite { get; set; } = false;
    public int NombreEssais { get; set; } = 0;
}
