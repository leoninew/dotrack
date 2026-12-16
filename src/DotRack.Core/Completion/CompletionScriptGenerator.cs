using System.Text;

namespace DotRack.Core.Completion;

/// <summary>
/// Generates standard shell auto-completion registration scripts for PowerShell, Bash, and Zsh,
/// parameterized by <c>commandName</c> to support white-label DotRack hosts.
/// </summary>
public static class CompletionScriptGenerator
{
    /// <summary>
    /// Generates a shell completion setup script for <paramref name="shell"/> targeting <paramref name="commandName"/>.
    /// </summary>
    public static string Generate(CompletionShell shell, string commandName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        var cmd = commandName.Trim();
        var funcName = BuildSafeIdentifier(cmd);

        return shell switch
        {
            CompletionShell.PowerShell => GeneratePowerShell(cmd),
            CompletionShell.Bash => GenerateBash(cmd, funcName),
            CompletionShell.Zsh => GenerateZsh(cmd, funcName),
            _ => throw new ArgumentOutOfRangeException(nameof(shell), shell, "Unsupported completion shell."),
        };
    }

    private static string GeneratePowerShell(string cmd)
    {
        var escaped = cmd.Replace("'", "''", StringComparison.Ordinal);
        return $$"""
            # PowerShell auto-completion for '{{escaped}}'
            # Add to your $PROFILE: {{cmd}} completion powershell | Out-String | Invoke-Expression
            Register-ArgumentCompleter -Native -CommandName '{{escaped}}' -ScriptBlock {
                param($wordToComplete, $commandAst, $cursorPosition)
                $line = $commandAst.ToString()
                & '{{escaped}}' __complete --line $line --position $cursorPosition 2>$null | ForEach-Object {
                    if (-not [string]::IsNullOrWhiteSpace($_)) {
                        [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)
                    }
                }
            }
            """;
    }

    private static string GenerateBash(string cmd, string funcName)
    {
        return $$"""
            # Bash auto-completion for '{{cmd}}'
            # Add to ~/.bashrc: eval "$({{cmd}} completion bash)"
            _{{funcName}}_completions() {
                local completions
                completions="$({{cmd}} __complete --line "${COMP_LINE}" --position "${COMP_POINT}" 2>/dev/null)"
                local IFS=$'\n'
                COMPREPLY=( $(compgen -W "${completions}" -- "${COMP_WORDS[COMP_CWORD]}") )
            }
            complete -o default -F _{{funcName}}_completions {{cmd}}
            """;
    }

    private static string GenerateZsh(string cmd, string funcName)
    {
        return $$"""
            #compdef {{cmd}}
            # Zsh auto-completion for '{{cmd}}'
            # Add to ~/.zshrc: eval "$({{cmd}} completion zsh)"
            _{{funcName}}_completions() {
                local -a candidates
                candidates=(${(f)"$({{cmd}} __complete --line "$BUFFER" --position "$CURSOR" 2>/dev/null)"})
                compadd -a candidates
            }
            compdef _{{funcName}}_completions {{cmd}}
            """;
    }

    private static string BuildSafeIdentifier(string commandName)
    {
        var sb = new StringBuilder(commandName.Length);
        foreach (var c in commandName)
        {
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
        }

        return sb.Length == 0 ? "dotrack" : sb.ToString();
    }
}
