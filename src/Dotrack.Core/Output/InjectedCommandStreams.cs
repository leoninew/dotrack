using System.Text;
using Dotrack.Abstractions.Output;

namespace Dotrack.Core.Output;

/// <summary>
/// Injectable <see cref="ICommandStreams"/> implementation for unit testing and custom white-label hosts
/// that avoids touching process-global <see cref="Console"/> handles.
/// </summary>
public sealed class InjectedCommandStreams : ICommandStreams
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TextReader? _explicitInputReader;
    private readonly Stream? _inputStream;
    private readonly Stream? _outputStream;
    private readonly Stream? _errorStream;
    private readonly TextWriter? _fallbackOutputWriter;
    private readonly TextWriter? _fallbackErrorWriter;
    private TextReader? _lazyInputReader;

    /// <summary>
    /// Initializes a new instance of the <see cref="InjectedCommandStreams"/> class.
    /// </summary>
    /// <param name="standardInput">Optional injected text reader for <c>stdin</c>.</param>
    /// <param name="inputStream">Optional raw binary stream for <c>stdin</c>.</param>
    /// <param name="outputStream">Optional raw binary stream for <c>stdout</c>.</param>
    /// <param name="errorStream">Optional raw binary stream for <c>stderr</c>.</param>
    /// <param name="fallbackOutputWriter">Optional <see cref="TextWriter"/> bridged when <paramref name="outputStream"/> is omitted.</param>
    /// <param name="fallbackErrorWriter">Optional <see cref="TextWriter"/> bridged when <paramref name="errorStream"/> is omitted.</param>
    /// <param name="isInputRedirected">Optional override for <see cref="IsInputRedirected"/>.</param>
    /// <param name="isOutputRedirected">Optional override for <see cref="IsOutputRedirected"/>.</param>
    /// <param name="isErrorRedirected">Optional override for <see cref="IsErrorRedirected"/>.</param>
    public InjectedCommandStreams(
        TextReader? standardInput = null,
        Stream? inputStream = null,
        Stream? outputStream = null,
        Stream? errorStream = null,
        TextWriter? fallbackOutputWriter = null,
        TextWriter? fallbackErrorWriter = null,
        bool? isInputRedirected = null,
        bool? isOutputRedirected = null,
        bool? isErrorRedirected = null)
    {
        _explicitInputReader = standardInput;
        _inputStream = inputStream;
        _outputStream = outputStream;
        _errorStream = errorStream;
        _fallbackOutputWriter = fallbackOutputWriter;
        _fallbackErrorWriter = fallbackErrorWriter;

        IsInputRedirected = isInputRedirected ?? (inputStream is not null || standardInput is not null);
        IsOutputRedirected = isOutputRedirected ?? (outputStream is not null || fallbackOutputWriter is not null);
        IsErrorRedirected = isErrorRedirected ?? (errorStream is not null || fallbackErrorWriter is not null);
    }

    /// <inheritdoc />
    public TextReader StandardInput
    {
        get
        {
            if (_explicitInputReader is not null)
            {
                return _explicitInputReader;
            }

            if (_inputStream is not null)
            {
                return _lazyInputReader ??= new StreamReader(
                    _inputStream,
                    Utf8NoBom,
                    detectEncodingFromByteOrderMarks: true,
                    bufferSize: 4096,
                    leaveOpen: true);
            }

            return TextReader.Null;
        }
    }

    /// <inheritdoc />
    public bool IsInputRedirected { get; }

    /// <inheritdoc />
    public bool IsOutputRedirected { get; }

    /// <inheritdoc />
    public bool IsErrorRedirected { get; }

    /// <inheritdoc />
    public Stream OpenStandardInput()
    {
        if (_inputStream is not null)
        {
            return new NonClosingStream(_inputStream);
        }

        if (_explicitInputReader is not null)
        {
            var text = _explicitInputReader.ReadToEnd();
            return new MemoryStream(Utf8NoBom.GetBytes(text), writable: false);
        }

        return Stream.Null;
    }

    /// <inheritdoc />
    public Stream OpenStandardOutput()
    {
        if (_outputStream is not null)
        {
            return new NonClosingStream(_outputStream);
        }

        if (_fallbackOutputWriter is not null)
        {
            return new TextWriterBridgeStream(_fallbackOutputWriter);
        }

        return Stream.Null;
    }

    /// <inheritdoc />
    public Stream OpenStandardError()
    {
        if (_errorStream is not null)
        {
            return new NonClosingStream(_errorStream);
        }

        if (_fallbackErrorWriter is not null)
        {
            return new TextWriterBridgeStream(_fallbackErrorWriter);
        }

        return Stream.Null;
    }

    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => inner.WriteAsync(buffer, offset, count, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.WriteAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (inner.CanWrite)
                {
                    inner.Flush();
                }
            }

            base.Dispose(disposing);
        }
    }

    private sealed class TextWriterBridgeStream(TextWriter writer) : Stream
    {
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => writer.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken)
            => writer.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return;
            }

            var maxChars = Encoding.UTF8.GetMaxCharCount(buffer.Length);
            var chars = new char[maxChars];
            var written = _decoder.GetChars(buffer, chars, flush: false);
            if (written > 0)
            {
                writer.Write(chars, 0, written);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                var remaining = new char[4];
                var count = _decoder.GetChars(ReadOnlySpan<byte>.Empty, remaining, flush: true);
                if (count > 0)
                {
                    writer.Write(remaining, 0, count);
                }

                writer.Flush();
            }

            base.Dispose(disposing);
        }
    }
}
