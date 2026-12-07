"""Analyze ONLY generated test audio; never reads a user's recording."""
import json
import sys
import wave
from pathlib import Path
import numpy as np

root = Path(sys.argv[1])
reference = np.fromfile(root / "reference.pcm", dtype="<i2").reshape(-1, 2).astype(np.float64) / 32768
with wave.open(str(root / "decoded.wav"), "rb") as wav:
    assert wav.getnchannels() == 2 and wav.getframerate() == 44100
    decoded = np.frombuffer(wav.readframes(wav.getnframes()), dtype="<i2").reshape(-1, 2).astype(np.float64) / 32768
# Account for AAC priming without realigning individual packets: a repeated or
# missing block would still fail the window-by-window continuity check.
best = None
for lag in range(-128, 129):
    start = max(0, -lag) + 4410
    n = 12000
    a = reference[start:start+n]
    b = decoded[start+lag:start+lag+n]
    error = np.mean((a-b)**2)
    if best is None or error < best[0]:
        best = (float(error), lag)
lag = best[1]
start = max(0, -lag) + 4410
end = min(len(reference), len(decoded)-lag)-4410
a, b = reference[start:end], decoded[start+lag:end+lag]
correlations = []
for offset in range(0, len(a)-2205, 2205):
    for channel in range(2):
        correlations.append(float(np.corrcoef(a[offset:offset+2205, channel], b[offset:offset+2205, channel])[0, 1]))
result = {
    "reference_samples": len(reference), "decoded_samples": len(decoded),
    "alignment_samples": lag, "minimum_50ms_correlation": min(correlations),
    "maximum_interior_sample_step": float(np.max(np.abs(np.diff(b, axis=0)))),
    "source": "synthetic 440/660 Hz stereo; no captured device data",
}
assert result["minimum_50ms_correlation"] > 0.97, result
assert result["maximum_interior_sample_step"] < 0.15, result
result["status"] = "PASS"
(root / "tone-analysis.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
print(json.dumps(result, indent=2))
