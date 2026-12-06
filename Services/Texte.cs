namespace Agent24.Services;

public static class Texte
{
    // 22901020304 -> "+229 01 02 03 04 05" ; autre indicatif -> "+" suivi des chiffres.
    public static string FormaterNumero(string? numero)
    {
        var chiffres = new string((numero ?? "").Where(char.IsDigit).ToArray());
        if (chiffres.Length == 0) return "";

        if (!chiffres.StartsWith("229")) return "+" + chiffres;

        var groupes = new List<string> { "229" };
        var reste = chiffres[3..];
        for (var i = 0; i < reste.Length; i += 2)
            groupes.Add(reste.Substring(i, Math.Min(2, reste.Length - i)));
        return "+" + string.Join(" ", groupes);
    }
}
