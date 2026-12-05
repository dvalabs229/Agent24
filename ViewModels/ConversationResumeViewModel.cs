using Agent24.Models;

namespace Agent24.ViewModels;

// Une ligne de la liste des conversations.
public class ConversationResumeViewModel
{
    public int Id { get; set; }
    // Nom du client s'il est connu, sinon son numéro sans suffixe WhatsApp.
    public string NomAffichage { get; set; } = "";
    public string ApercuDernierMessage { get; set; } = "";
    public DateTime DateDernierMessage { get; set; }
    public ModeConversation Mode { get; set; }
}
