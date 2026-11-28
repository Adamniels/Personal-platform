using System.Text;

namespace DevFlow.Protocol;

/// <summary>
/// How a project is named where Docker and a shell read it: in the names of its workers'
/// containers and images, which <c>sync</c> answers as a slot's <c>project_name</c>. Here so Dev
/// flow and the machine program name a project the same way. See "Workers" in
/// devflow/README.md.
/// </summary>
public static class ContainerNames
{
    /// <summary>The most characters of a project's name.</summary>
    private const int MostName = 40;

    /// <summary>
    /// The project's name from its repository's: lowercase, every run of characters other than
    /// ASCII letters and digits one hyphen, no hyphen at either end, at most 40 characters;
    /// <c>project</c> when nothing is left. So it is a valid Docker image and container name, and a
    /// file name and a word the shell reads as it is.
    /// </summary>
    public static string Project(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var name = new StringBuilder();
        foreach (var c in repository.ToLowerInvariant())
        {
            if (char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))
            {
                name.Append(c);
            }
            else if (name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        var text = name.ToString().TrimEnd('-');
        if (text.Length > MostName)
        {
            text = text[..MostName].TrimEnd('-');
        }

        return text.Length == 0 ? "project" : text;
    }
}