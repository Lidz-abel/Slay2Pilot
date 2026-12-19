using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

// Wire layout of AlphaDefect's public v29 observation. All indices refer to
// this frame. Never combine the legal actions from two consecutive requests.
internal static class Frame
{
    public static readonly string[] InputNames = ["header", "tokens", "token_features", "candidates", "candidate_features"];

    public static float[] Predict(byte[] bytes, InferenceSession session)
    {
        static void Check(bool valid)
        {
            if (!valid) throw new InvalidDataException("Invalid v29 observation");
        }
        Check(bytes.Length is >= 140 and <= 2_000_000);
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        long[] Integers(int count)
        {
            var values = new long[count];
            for (int i = 0; i < count; i++) values[i] = reader.ReadInt32();
            return values;
        }
        float[] Features(int count)
        {
            var values = new float[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = reader.ReadSingle();
                Check(float.IsFinite(values[i]));
            }
            return values;
        }

        var header = Integers(34);
        int n = (int)header[2], m = (int)header[3];
        Check(header[0] == 29 && header[1] is >= 1 and <= 11 && header[4] == 0);
        Check(n is >= 1 and <= 8192 && m is >= 1 and <= 4096);
        Check(bytes.Length >= 140 + 4 * (37 * n + 25 * m));
        var tokens = Integers(n * 5);
        for (int i = 0; i < tokens.Length; i += 5)
        {
            Check((tokens[i] == 1) == (i == 0) && tokens[i] is not (17 or 20));
            Check(tokens[i+1] is >= 0 and < 4096 && tokens[i+4] is >= 0 and < 4096);
            Check(tokens[i+3] >= -1 && tokens[i+3] < n);
        }
        var tokenFeatures = Features(n * 30);
        for (int i = 0; i < n * 2; i++) Check(reader.ReadSingle() == 0);
        var candidates = Integers(m * 5);
        for (int i = 0; i < candidates.Length; i += 5)
        {
            Check(candidates[i] is >= 1 and <= 18 && candidates[i+3] is >= 0 and < 4096);
            Check(candidates[i+1] >= -1 && candidates[i+1] < n && candidates[i+2] >= -1 && candidates[i+2] < n);
        }
        var candidateFeatures = Features(m * 20);
        var labelBytes = reader.ReadInt32();
        Check(labelBytes == bytes.Length - reader.BaseStream.Position);
        var labels = JsonSerializer.Deserialize<string[]>(bytes.AsSpan((int)reader.BaseStream.Position));
        Check(labels != null && labels.Length == m && labels.All(s => s != null));

        using var h = OrtValue.CreateTensorValueFromMemory(header, [34L]);
        using var t = OrtValue.CreateTensorValueFromMemory(tokens, [n, 5L]);
        using var f = OrtValue.CreateTensorValueFromMemory(tokenFeatures, [n, 30L]);
        using var a = OrtValue.CreateTensorValueFromMemory(candidates, [m, 5L]);
        using var b = OrtValue.CreateTensorValueFromMemory(candidateFeatures, [m, 20L]);
        using var run = new RunOptions();
        using var outputs = session.Run(run, InputNames, new[] { h, t, f, a, b }, session.OutputNames);
        var distribution = outputs[0].GetTensorDataAsSpan<float>().ToArray();
        Check(distribution.Length == m && distribution.All(x => x is >= 0 and <= 1));
        Check(Math.Abs(distribution.Sum(x => (double)x) - 1) < 1e-5);
        return distribution;
    }
}
