using System.Text;
using Apollo.Infrastructure.Workers;

namespace Apollo.Compilation.Worker;

public sealed class WorkerConsoleWriter(RunOutput output) : TextWriter
{
    private readonly StringBuilder _buffer = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        if (value == '\n')
        {
            Flush();
        }
        else if (value != '\r')
        {
            _buffer.Append(value);
        }
    }

    public override void Write(string? value)
    {
        if (value == null) return;

        foreach (var c in value)
        {
            Write(c);
        }
    }

    public override void WriteLine(string? value)
    {
        Write(value);
        Flush();
    }

    public override void WriteLine()
    {
        Flush();
    }

    public override void Flush()
    {
        if (_buffer.Length == 0) return;

        var message = _buffer.ToString();
        _buffer.Clear();

        output.WriteLine(message);
    }
}
