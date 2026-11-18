from pathlib import Path
import cv2, numpy as np, imageio_ffmpeg, subprocess, urllib.request
root = Path(__file__).resolve().parent.parent / 'test-assets'
root.mkdir(exist_ok=True)
photo = root / 'two-people.jpg'
if not photo.exists(): urllib.request.urlretrieve('https://raw.githubusercontent.com/ultralytics/assets/main/im/zidane.jpg', photo)
im = cv2.imread(str(photo)); im = cv2.resize(im, (960, 540))
blank = np.zeros_like(im)
ffmpeg = imageio_ffmpeg.get_ffmpeg_exe()
for name, count in [('two-people', 150), ('empty', 30), ('long', 1800)]:
    out = root / (name + '.mp4')
    p = subprocess.Popen([ffmpeg, '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', '960x540', '-r', '30', '-i', '-', '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-preset', 'ultrafast', str(out)], stdin=subprocess.PIPE)
    for i in range(count): p.stdin.write((blank if name == 'empty' or i < 30 else im).tobytes())
    p.stdin.close()
    if p.wait(): raise RuntimeError('ffmpeg failed')
# Select irregular frames from a CFR stream, preserving their presentation timestamps.
vfr = root / 'vfr.mp4'
subprocess.run([ffmpeg, '-y', '-loglevel', 'error', '-i', str(root / 'two-people.mp4'), '-vf', "select='if(lt(n,60),not(mod(n,2)),not(mod(n,5)))'", '-fps_mode', 'vfr', '-c:v', 'libx264', '-pix_fmt', 'yuv420p', str(vfr)], check=True)
(root / 'vfr.mp4.pts').write_text('\n'.join(str(i * 1000 / 30) for i in range(150) if (i < 60 and i % 2 == 0) or (i >= 60 and i % 5 == 0)))
print(root)

