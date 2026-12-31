using System.Runtime.InteropServices;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Hooto.Audio;

public sealed class VoiceMonitor
{
    internal static string ModelPath => Path.Combine(AppContext.BaseDirectory, "Audio", "Models", "silero_vad.onnx");
    private readonly Func<IWaveIn>? source;
    private double level;
    internal double Level => Volatile.Read(ref level);

    // Share the VAD frame with the light. This envelope never affects turn timing.
    internal static double Strength(ReadOnlySpan<short> frame, double probability, ref int release)
    {
        if (probability >= .44) release = 6;
        else if (release > 0) release--;
        if (release == 0) return 0;
        double energy = 0;
        foreach (double sample in frame) energy += sample * sample;
        double db = 10 * Math.Log10(Math.Max(1, energy / frame.Length) / (32768.0 * 32768.0));
        double u = Math.Clamp((db + 62) / 52, 0, 1);
        return (.12 * u + .88 * Math.Pow(u, 1.33)) * (release / 6.0);
    }

    public VoiceMonitor() { }
    internal VoiceMonitor(Func<IWaveIn> source) => this.source = source;

    private readonly record struct Block(byte[] Bytes, long Timestamp);

    // Called once per enabled session, on a worker without the tray synchronization context.
    internal async Task RunAsync(Action<bool, long> changed, TimeProvider clock, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        using var vad = new SileroVad(ModelPath);
        using var device = source is null ? WasapiCapture.GetDefaultCaptureDevice() : null;
        using IWaveIn capture = source?.Invoke() ?? new WasapiCapture(device!, true, 40);
        capture.WaveFormat = new WaveFormat(16000, 16, 1);
        var queue = Channel.CreateBounded<Block>(new BoundedChannelOptions(16) { SingleReader = true });
        Exception? failure = null;
        void Fail(Exception error)
        {
            Interlocked.CompareExchange(ref failure, error, null);
            queue.Writer.TryComplete();
        }

        void Receive(object? sender, WaveInEventArgs e)
        {
            if (stop.IsCancellationRequested || e.BytesRecorded == 0) return;
            if ((e.BytesRecorded & 1) != 0 || e.BytesRecorded > e.Buffer.Length || e.BytesRecorded < 0)
            {
                Fail(new InvalidDataException("Invalid PCM16 block."));
                return;
            }
            var timestamp = clock.GetTimestamp();
            var data = e.Buffer.AsSpan(0, e.BytesRecorded).ToArray();
            if (!queue.Writer.TryWrite(new Block(data, timestamp)))
                Fail(new IOException("Audio queue overflow."));
        }

        void Stopped(object? sender, StoppedEventArgs e) =>
            Fail(e.Exception ?? new IOException("Microphone stopped."));

        var frame = new short[512];
        int release = 0;
        int filled = 0;
        bool? speaking = null;
        capture.DataAvailable += Receive;
        capture.RecordingStopped += Stopped;
        try
        {
            stop.ThrowIfCancellationRequested();
            capture.StartRecording();
            while (true)
            {
                await queue.Reader.WaitToReadAsync(stop).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(1), clock, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if (Volatile.Read(ref failure) is { } error) throw error;
                if (!queue.Reader.TryRead(out var block)) throw new IOException("Audio input ended.");
                var samples = MemoryMarshal.Cast<byte, short>(block.Bytes.AsSpan());
                while (!samples.IsEmpty)
                {
                    int take = Math.Min(samples.Length, frame.Length - filled);
                    samples[..take].CopyTo(frame.AsSpan(filled));
                    samples = samples[take..];
                    filled += take;
                    if (filled != frame.Length) continue;

                    filled = 0;
                    var probability = vad.Predict(frame);
                    Volatile.Write(ref level, Strength(frame, probability, ref release));
                    bool voiced = probability >= 0.5f;
                    if (Volatile.Read(ref failure) is { } interrupted) throw interrupted;
                    if (voiced == speaking) continue;
                    speaking = voiced;
                    long remaining = samples.Length * clock.TimestampFrequency / 16000;
                    changed(voiced, block.Timestamp - remaining);
                }
            }
        }
        finally
        {
            Volatile.Write(ref level, 0);
            capture.DataAvailable -= Receive;
            capture.RecordingStopped -= Stopped;
            queue.Writer.TryComplete();
            capture.StopRecording();
        }
    }
}
