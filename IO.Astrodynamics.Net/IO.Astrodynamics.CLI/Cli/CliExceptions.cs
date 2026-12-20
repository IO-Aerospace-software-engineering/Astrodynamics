using System;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// An argument the command cannot read: an unknown object, enumeration value, unit or frame, a malformed number, epoch or
/// step, a combination of options the command refuses. Exit code 2 (R29 of #668).
/// </summary>
internal sealed class CliInputException : Exception
{
    public CliInputException(string message) : base(message)
    {
    }

    public CliInputException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The kernels of the command cannot be loaded: none given, a path that does not exist, or a file SPICE refuses. Exit
/// code 3 (R29 of #668).
/// </summary>
internal sealed class CliKernelException : Exception
{
    public CliKernelException(string message) : base(message)
    {
    }

    public CliKernelException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The reader of the standard output closed it (a broken pipe, <c>| head</c>): the command stops, exit code 1, the rows
/// it has not written are not read (#1043).
/// </summary>
internal sealed class CliOutputClosedException : Exception
{
    internal const string Text = "the standard output was closed by its reader (a broken pipe): the command stopped before its end.";

    public CliOutputClosedException(Exception innerException) : base(Text, innerException)
    {
    }
}
