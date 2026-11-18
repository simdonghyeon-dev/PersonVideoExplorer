"""Create a truncated MP4 with intact header metadata for decoder regression tests."""
from pathlib import Path
import subprocess
import imageio_ffmpeg

root = Path(__file__).resolve().parent.parent / "test-assets"
source = root / "two-people.mp4"
faststart = root / "two-people-faststart.mp4"
target = root / "truncated.mp4"
subprocess.run([
    imageio_ffmpeg.get_ffmpeg_exe(), "-y", "-loglevel", "error", "-i", str(source),
    "-c", "copy", "-movflags", "+faststart", str(faststart),
], check=True)
data = faststart.read_bytes()
target.write_bytes(data[:int(len(data) * 0.65)])
print(target)
