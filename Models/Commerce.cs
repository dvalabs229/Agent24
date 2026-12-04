namespace Agent24.Models;

public class Commerce
{
    public int Id { get; set; }
    public string Nom { get; set; } = "";

    // Texte libre : produits, tarifs, horaires, ton, consignes.
    public string FicheCommerce { get; set; } = "";

    public List<Conversation> Conversations { get; set; } = new();
}
