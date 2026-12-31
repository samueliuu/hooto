using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Hooto.Audio;

internal sealed class SileroVad : IDisposable
{
    private const int SampleRate = 16000;
    private const int FrameSamples = 512;
    private const int ContextSamples = 64;
    private const int InputSamples = FrameSamples + ContextSamples;
    private const int StateChannels = 128;
    private const int StateElements = 2 * StateChannels;

    private static readonly long[] InputShape = [1, InputSamples];
    private static readonly long[] StateShape = [2, 1, StateChannels];
    private static readonly long[] ScalarShape = [];
    private static readonly long[] OutputShape = [1, 1];

    private readonly string[] _inputNames = ["input", "state", "sr"];
    private readonly string[] _outputNames = ["output", "stateN"];
    private readonly float[] _input = new float[InputSamples];
    private readonly float[] _state = new float[StateElements];
    private readonly float[] _stateOutput = new float[StateElements];
    private readonly float[] _probability = new float[1];
    private readonly long[] _sampleRate = [SampleRate];
    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions;
    private readonly OrtValue[] _inputValues;
    private readonly OrtValue[] _outputValues;
    private bool _disposed;

    public SileroVad(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        InferenceSession session;
        using (var sessionOptions = new SessionOptions
        {
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        })
        {
            session = new InferenceSession(modelPath, sessionOptions);
        }

        RunOptions? runOptions = null;
        OrtValue? inputValue = null;
        OrtValue? stateValue = null;
        OrtValue? sampleRateValue = null;
        OrtValue? outputValue = null;
        OrtValue? stateNValue = null;

        try
        {
            ValidateModel(session);

            runOptions = new RunOptions();
            inputValue = OrtValue.CreateTensorValueFromMemory(_input, InputShape);
            stateValue = OrtValue.CreateTensorValueFromMemory(_state, StateShape);
            sampleRateValue = OrtValue.CreateTensorValueFromMemory(_sampleRate, ScalarShape);
            outputValue = OrtValue.CreateTensorValueFromMemory(_probability, OutputShape);
            stateNValue = OrtValue.CreateTensorValueFromMemory(_stateOutput, StateShape);

            _session = session;
            _runOptions = runOptions;
            _inputValues = [inputValue!, stateValue!, sampleRateValue!];
            _outputValues = [outputValue!, stateNValue!];
        }
        catch
        {
            _ = DisposeSafely(stateNValue, null);
            _ = DisposeSafely(outputValue, null);
            _ = DisposeSafely(sampleRateValue, null);
            _ = DisposeSafely(stateValue, null);
            _ = DisposeSafely(inputValue, null);
            _ = DisposeSafely(runOptions, null);
            _ = DisposeSafely(session, null);
            throw;
        }
    }

    public float Predict(ReadOnlySpan<short> samples)
    {
        ThrowIfDisposed();

        if (samples.Length != FrameSamples)
            throw new ArgumentException($"Expected exactly {FrameSamples} samples, got {samples.Length}.", nameof(samples));

        Span<float> frame = _input.AsSpan(ContextSamples, FrameSamples);
        for (int i = 0; i < FrameSamples; i++)
            frame[i] = samples[i] / 32768f;

        _session.Run(_runOptions, _inputNames, _inputValues, _outputNames, _outputValues);

        float probability = _probability[0];
        if (!float.IsFinite(probability) || probability < 0f || probability > 1f)
            throw new InvalidOperationException($"Silero VAD returned an invalid probability: {probability}.");

        _stateOutput.AsSpan().CopyTo(_state);
        _input.AsSpan(InputSamples - ContextSamples, ContextSamples)
            .CopyTo(_input.AsSpan(0, ContextSamples));

        return probability;
    }

    public void Reset()
    {
        ThrowIfDisposed();
        _state.AsSpan().Clear();
        _input.AsSpan().Clear();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        Exception? error = null;
        for (int i = _outputValues.Length - 1; i >= 0; i--)
            error = DisposeSafely(_outputValues[i], error);
        for (int i = _inputValues.Length - 1; i >= 0; i--)
            error = DisposeSafely(_inputValues[i], error);
        error = DisposeSafely(_runOptions, error);
        error = DisposeSafely(_session, error);

        GC.SuppressFinalize(this);

        if (error is not null)
            throw error;
    }

    private static void ValidateModel(InferenceSession session)
    {
        if (session.InputMetadata.Count != 3 || session.OutputMetadata.Count != 2)
            throw new InvalidOperationException("Silero VAD model has an unexpected input or output count.");

        ValidateNode(session.InputMetadata, "input", TensorElementType.Float, 1, InputSamples);
        ValidateNode(session.InputMetadata, "state", TensorElementType.Float, 2, 1, StateChannels);
        ValidateNode(session.InputMetadata, "sr", TensorElementType.Int64);
        ValidateNode(session.OutputMetadata, "output", TensorElementType.Float, 1, 1);
        ValidateNode(session.OutputMetadata, "stateN", TensorElementType.Float, 2, 1, StateChannels);
    }

    private static void ValidateNode(
        IReadOnlyDictionary<string, NodeMetadata> metadata,
        string name,
        TensorElementType elementType,
        params int[] expectedShape)
    {
        if (!metadata.TryGetValue(name, out NodeMetadata? node))
            throw new InvalidOperationException($"Silero VAD model is missing tensor '{name}'.");

        if (!node.IsTensor || node.ElementDataType != elementType)
            throw new InvalidOperationException($"Silero VAD model tensor '{name}' has an incompatible type.");

        int[] actualShape = node.Dimensions;
        if (actualShape.Length != expectedShape.Length)
            throw new InvalidOperationException($"Silero VAD model tensor '{name}' has an incompatible rank.");

        for (int i = 0; i < expectedShape.Length; i++)
        {
            if (actualShape[i] > 0 && actualShape[i] != expectedShape[i])
                throw new InvalidOperationException($"Silero VAD model tensor '{name}' has an incompatible shape.");
        }
    }

    private static Exception? DisposeSafely(IDisposable? resource, Exception? error)
    {
        if (resource is null)
            return error;

        try
        {
            resource.Dispose();
        }
        catch (Exception exception)
        {
            return error ?? exception;
        }

        return error;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SileroVad));
    }
}
