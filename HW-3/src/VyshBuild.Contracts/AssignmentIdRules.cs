namespace VyshBuild.Contracts;

public static class AssignmentIdRules
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100)
        {
            return false;
        }
        string id = value.Trim();
        if (id == "." || id == "..")
        {
            return false;
        }
        foreach (char symbol in id)
        {
            if (symbol == '/' || symbol == '\\' || char.IsControl(symbol))
            {
                return false;
            }
        }
        return true;
    }
}
