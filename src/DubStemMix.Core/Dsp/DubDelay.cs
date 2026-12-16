using DubStemMix.Core.Models;

namespace DubStemMix.Core.Dsp;

/// <summary>
/// Tape echo for dub. Every pass — including the first — goes through the filters and saturation, so
/// repeats darken and round like tape. The delay time glides (pitch dives when the knob moves) and the
/// saturation bounds self-oscillation. Three playback heads and ping-pong follow the original.
/// </summary>
public sealed class DubDelay
{
    private const int HeadCount = 3;
    private static readonly int[][] HeadPatterns =
    [
        [1, 0, 0], [0, 1, 0], [0, 0, 1], [1, 1, 0], [0, 1, 1], [1, 0, 1], [1, 1, 1],
    ];

    private DelayLine[] _line = [];
    private readonly float[,] _lowCut = new float[2, 2];
    private readonly float[,] _highCut = new float[2, 2];
    private float _sampleRate = 48000;
    private float _delaySamples;
    private float _feedback;
    private float _inputGain = 1;
    private float _pingPong;
    private float _tapeSpeed = 1;
    private float _stopLag;
    private double _wowPhase;
    private double _flutterPhase;

    private double _timeNorm = 0.62;
    private double _feedbackNorm = 0.5;
    private double _wowNorm = 0.25;
    private double _lowCutNorm = 0.45;
    private double _highCutNorm = 0.55;
    private int _heads;
    private double _pingPongNorm;
    private bool _hold;
    private bool _doubled;
    private bool _stopping;
    private float _lowCutA;
    private float _highCutA;
    private float _glide;
    private float _smooth;
    private float _wowDepth;
    private float _flutterDepth;
    private float _targetDelaySamples;
    private float _targetFeedback;
    private float _targetInputGain;
    private float _targetPingPong;
    private float _outScale;
    private float _fbScale;
    private float _taper;
    private float _maxDelay;
    private readonly bool[] _headActive = new bool[HeadCount];

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        int length = (int)(11f * sampleRate);
        if (_line.Length == 0 || _line[0].Length < length)
        {
            _line = [new DelayLine(length), new DelayLine(length)];
        }

        foreach (DelayLine line in _line)
        {
            line.Clear();
        }

        Array.Clear(_lowCut);
        Array.Clear(_highCut);
        _tapeSpeed = 1;
        _stopLag = 0;
        _wowPhase = 0;
        _flutterPhase = 0;
        UpdateCoefficients();
        _delaySamples = _targetDelaySamples;
        _feedback = _targetFeedback;
        _inputGain = _hold ? 0 : 1;
        _pingPong = _targetPingPong;
    }

    public void SetParameters(double timeNorm, double feedbackNorm, double wowNorm, double lowCutNorm,
        double highCutNorm, int heads, double pingPongNorm, bool hold, bool doubled, bool stopping)
    {
        _timeNorm = Math.Clamp(timeNorm, 0, 1);
        _feedbackNorm = Math.Clamp(feedbackNorm, 0, 1);
        _wowNorm = Math.Clamp(wowNorm, 0, 1);
        _lowCutNorm = Math.Clamp(lowCutNorm, 0, 1);
        _highCutNorm = Math.Clamp(highCutNorm, 0, 1);
        _heads = Math.Clamp(heads, 0, HeadPatterns.Length - 1);
        _pingPongNorm = Math.Clamp(pingPongNorm, 0, 1);
        _hold = hold;
        _doubled = doubled;
        _stopping = stopping;
        UpdateCoefficients();
    }

    private void UpdateCoefficients()
    {
        float sr = _sampleRate;
        float doubled = _doubled ? 0.5f : 1f;
        _targetDelaySamples = Math.Clamp(
            FXParameter.delayTime.Value(_timeNorm) * doubled, 0.02f, 3.5f) * sr;
        _targetFeedback = _hold
            ? 1f
            : Math.Clamp(FXParameter.delayFeedback.Value(_feedbackNorm), 0f, 1.15f);
        _targetInputGain = _hold ? 0f : 1f;
        _targetPingPong = (float)Math.Clamp(_pingPongNorm, 0, 1);
        int[] heads = HeadPatterns[_heads];
        int activeHeads = 0;
        for (int head = 0; head < HeadCount; head++)
        {
            _headActive[head] = heads[head] != 0;
            if (_headActive[head]) activeHeads++;
        }

        _outScale = 1f / MathF.Sqrt(activeHeads);
        _fbScale = 1f / activeHeads;
        _lowCutA = DspMath.Smooth(1f / (DspMath.TwoPi * Math.Clamp(
            (float)FXParameter.delayLowCut.Value(_lowCutNorm), 10f, 4000f)), sr);
        _highCutA = DspMath.Smooth(1f / (DspMath.TwoPi * Math.Clamp(
            (float)FXParameter.delayHighCut.Value(_highCutNorm), 200f, 20000f)), sr);
        _maxDelay = _line.Length > 0 ? _line[0].MaxDelay : 1f;
        _taper = _stopping ? 1f / (0.9f * sr) : 1f / (0.35f * sr);
        _glide = DspMath.Smooth(0.12f, sr);
        _smooth = DspMath.Smooth(0.02f, sr);
        _wowDepth = (float)(_wowNorm * _wowNorm * 0.004f * sr);
        _flutterDepth = (float)(_wowNorm * _wowNorm * 0.0004f * sr);
    }

    public void Reset()
    {
        foreach (DelayLine line in _line)
        {
            line.Clear();
        }

        Array.Clear(_lowCut);
        Array.Clear(_highCut);
        _wowPhase = 0;
        _flutterPhase = 0;
        _tapeSpeed = 1;
        _stopLag = 0;
    }

    public void Process(float inL, float inR, out float outL, out float outR)
    {
        if (_line.Length < 2)
        {
            outL = outR = 0;
            return;
        }

        float sr = _sampleRate;
        _delaySamples += (_targetDelaySamples - _delaySamples) * _glide;
        _feedback += (_targetFeedback - _feedback) * _smooth;
        _inputGain += (_targetInputGain - _inputGain) * _smooth;
        _pingPong += (_targetPingPong - _pingPong) * _smooth;

        if (_stopping)
        {
            _tapeSpeed = Math.Clamp(_tapeSpeed - _taper * (0.35f + 1.3f * (1f - _tapeSpeed)), 0f, 1f);
            _stopLag = MathF.Min(_stopLag + 1f - _tapeSpeed, _maxDelay);
        }
        else if (_tapeSpeed < 1f || _stopLag > 0f)
        {
            _tapeSpeed = MathF.Min(1f, _tapeSpeed + _taper);
            _stopLag += -_stopLag * _glide;
            if (_stopLag < 0.5f) _stopLag = 0;
        }

        float tapeGain = _tapeSpeed * _tapeSpeed;
        float pp = _pingPong;
        float mono = 0.5f * (inL + inR);
        _wowPhase += DspMath.TwoPi * 0.43 / sr;
        _flutterPhase += DspMath.TwoPi * 5.7 / sr;
        if (_wowPhase > DspMath.TwoPi) _wowPhase -= DspMath.TwoPi;
        if (_flutterPhase > DspMath.TwoPi) _flutterPhase -= DspMath.TwoPi;
        float flutter = _flutterDepth * MathF.Sin((float)_flutterPhase);

        float headSum0 = 0;
        float headSum1 = 0;
        float headMean0 = 0;
        float headMean1 = 0;
        for (int c = 0; c < 2; c++)
        {
            float wobble = _wowDepth * MathF.Sin((float)_wowPhase + c * DspMath.Pi * 0.5f) + flutter;
            float baseDelay = _delaySamples + wobble;
            float sum = 0;
            for (int head = 0; head < HeadCount; head++)
            {
                if (!_headActive[head]) continue;
                sum += _line[c].TapFractional(Math.Clamp(
                    baseDelay * (head + 1) + _stopLag, 4f, _maxDelay));
            }

            if (c == 0)
            {
                headSum0 = sum * _outScale;
                headMean0 = sum * _fbScale;
            }
            else
            {
                headSum1 = sum * _outScale;
                headMean1 = sum * _fbScale;
            }
        }

        for (int c = 0; c < 2; c++)
        {
            float input = (1f - pp) * (c == 0 ? inL : inR) + pp * (c == 0 ? mono : 0f);
            float returned = (1f - pp) * (c == 0 ? headMean0 : headMean1)
                             + pp * (c == 0 ? headMean1 : headMean0);
            float x = _inputGain * input + _feedback * tapeGain * returned;
            if (!_hold)
            {
                for (int stage = 0; stage < 2; stage++)
                {
                    _lowCut[c, stage] += _lowCutA * (x - _lowCut[c, stage]);
                    x -= _lowCut[c, stage];
                }

                for (int stage = 0; stage < 2; stage++)
                {
                    _highCut[c, stage] += _highCutA * (x - _highCut[c, stage]);
                    x = _highCut[c, stage];
                }

                x = DspMath.SoftClip(x);
            }
            else
            {
                x = Math.Clamp(x, -1f, 1f);
            }

            _line[c].Write(x);
        }

        outL = headSum0 * tapeGain;
        outR = headSum1 * tapeGain;
    }
}
