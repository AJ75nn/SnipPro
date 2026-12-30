"""Optional offline comparison. Run with Python, numpy, opencv-python and imageio-ffmpeg.
All inputs are generated here. Only the benchmark uses FFmpeg. No user media is read.
"""
import csv
from pathlib import Path
import re
import subprocess
import time

import cv2
import imageio_ffmpeg
import numpy as np

ff = imageio_ffmpeg.get_ffmpeg_exe()
out = Path(__file__).resolve().parents[1] / "dist" / "encoder-lab"
out.mkdir(parents=True, exist_ok=True)
ref = out / "reference.mkv"
fps, frames = 30, 180
base = [ff, "-nostdin", "-y", "-hide_banner", "-loglevel", "error"]

def run(args):
    proc = subprocess.run(args, capture_output=True, text=True)
    if proc.returncode:
        raise RuntimeError(proc.stderr[-1200:])
    return proc.stderr

def fixture():
    # Mixed fine text, static content, scrolling, line drawings, gradients and motion.
    grid = np.full((1080 + 1200, 960, 3), 247, np.uint8)
    for i in range(98):
        y = 23 * i
        if i % 2:
            grid[y:y+23] = [249, 240, 231]
        label = f"{i:03d}     Member {i*73:04d}    Width {1050 + i:04d} mm       {i*317.42:>10.2f}      Rev. {i%7}"
        cv2.putText(grid, label, (16, y+16), cv2.FONT_HERSHEY_SIMPLEX, .48, (65, 43, 22), 1, cv2.LINE_AA)
        cv2.line(grid, (0, y), (959, y), (208, 208, 208), 1)
    y, x = np.mgrid[:1080, :960]
    background = np.stack([55 + x // 6, 32 + y // 7, 40 + x // 12], axis=2).astype(np.uint8)
    source = subprocess.Popen(base + ["-f","rawvideo","-pixel_format","bgr24","-s","1920x1080","-r",str(fps),"-i","-",
                                    "-vf","format=yuv420p","-c:v","ffv1","-threads","4",str(ref)], stdin=subprocess.PIPE)
    with source.stdin as pipe:
        for i in range(frames):
            offset = max(0, min(1200, (i-30)*10))
            canvas = np.empty((1080,1920,3), np.uint8)
            canvas[:,:960] = grid[offset:offset+1080]
            canvas[:,960:] = background
            for j in range(60):
                a = i*.018+j*.10472
                px, py = int(1440 + 424*np.cos(a)), int(525 + 422*np.sin(a))
                cv2.line(canvas, (px,py), (int(1440+215*np.sin(a*3)), int(525+215*np.cos(a*3))),
                         (245, 245, 245) if j%3 else (30, 180, 240), 1, cv2.LINE_AA)
            cv2.rectangle(canvas, (18, (i*4)%1030), (735, (i*4)%1030+24), (41, 113, 195), 2)
            cv2.circle(canvas, (i*10+38, 500+int(255*np.sin(i*.07))), 12, (30,75,238), -1, cv2.LINE_AA)
            pipe.write(canvas.tobytes())
    if source.wait():
        raise RuntimeError("Reference generation failed")

def measure(path):
    # Compare identical frame numbers. MKV millisecond rounding otherwise pairs adjacent frames.
    filters = ("[0:v]format=yuv420p,settb=AVTB,setpts=N/(30*TB),split=2[d][d1];"
               "[1:v]format=yuv420p,settb=AVTB,setpts=N/(30*TB),split=2[r][r1];"
               "[d][r]libvmaf=n_threads=6[all];[d1]crop=960:1080:0:0[dc];"
               "[r1]crop=960:1080:0:0[rc];[dc][rc]ssim[text]")
    log = run([ff, "-nostdin", "-hide_banner", "-nostats", "-i", str(path), "-i", str(ref),
               "-filter_complex",filters,"-map","[all]","-map","[text]","-f","null","-"])
    if not re.search(r"frame=\s*180\b", log):
        raise RuntimeError(log[-500:])
    return [float(re.search(pattern, log).group(1)) for pattern in (r"VMAF score: ([\d.]+)",r"SSIM Y:([\d.]+)")]

def bench():
    fixture()
    assert measure(ref)[1] == 1.0
    print("Fixture ready", flush=True)
    with (out/"results.csv").open("w",newline="",encoding="utf8") as file:
        table=csv.writer(file)
        table.writerow(["encoder","bits","target_kbps","actual_kbps","MB_per_minute","encode_fps","VMAF","text_SSIM_Y"])
        for rate in (1500,4000):
            for enc,bits in [("h264_nvenc",8),("hevc_nvenc",8),("hevc_nvenc",10),("av1_nvenc",8),("av1_nvenc",10),
                             ("libx264",8),("libx265",8),("libx265",10)]:
                dest=out/f"{enc}-{bits}-{rate}.mp4"
                gpu=enc.endswith("nvenc")
                pix="yuv420p" if bits==8 else "p010le" if gpu else "yuv420p10le"
                opts=["-preset","p5","-tune","hq","-rc","vbr","-multipass","fullres","-rc-lookahead","16"] if gpu else ["-preset","medium","-threads","8"]
                if enc=="libx265":
                    opts+=["-x265-params","pools=8:log-level=error"]
                if "hevc" in enc or "265" in enc:
                    opts+=["-tag:v","hvc1"]
                start=time.perf_counter()
                run(base+["-i",str(ref),"-an","-c:v",enc,"-pix_fmt",pix,"-g","60","-b:v",f"{rate}k",
                          "-maxrate",f"{2*rate}k","-bufsize",f"{2*rate}k"]+opts+[str(dest)])
                speed=frames/(time.perf_counter()-start)
                mb_per_min=dest.stat().st_size*60*fps/frames/1e6
                vmaf,ssim=measure(dest)
                row=[enc,bits,rate,round(mb_per_min*8000/60),round(mb_per_min,2),round(speed,1),round(vmaf,3),round(ssim,6)]
                print(*row, flush=True)
                table.writerow(row)
                file.flush()

if __name__ == "__main__":
    bench()
