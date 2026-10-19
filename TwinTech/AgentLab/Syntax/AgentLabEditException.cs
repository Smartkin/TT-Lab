using System;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// An edit of a script (<see cref="BehaviourEdits"/>) that isn't made, with the reason: the script doesn't read, what it names isn't
/// there or is ambiguous, a name can't be used, what's given doesn't read where it goes, or the script wouldn't read after it
/// </summary>
public sealed class AgentLabEditException : Exception
{
    /// <summary>
    /// The edit isn't made for the reason
    /// </summary>
    public AgentLabEditException(string message, Exception innerException = null) : base(message, innerException)
    {
    }
}
