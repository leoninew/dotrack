namespace DotRack.Core.Completion;

/// <summary>
/// Supported interactive shell targets for <c>completion &lt;shell&gt;</c> script generation.
/// </summary>
public enum CompletionShell
{
    /// <summary>PowerShell (<c>Register-ArgumentCompleter</c>).</summary>
    PowerShell = 0,

    /// <summary>GNU Bash (<c>complete -F</c>).</summary>
    Bash = 1,

    /// <summary>Zsh (<c>compdef</c>).</summary>
    Zsh = 2,
}
