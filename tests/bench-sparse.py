"""Lossless change-recording feasibility. Run after bench-encoders.py.
The reference decoded to BGR8 is the baseline for the exact round trip.
"""
import csv
import importlib.util
from pathlib import Path
import subprocess
import zlib

import cv2
import numpy as np

spec = importlib.util.spec_from_file_location("bench", Path(__file__).with_name("bench-encoders.py"))
bench = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bench)
ff, ref, out = bench.ff, bench.ref, bench.out


def sparse(moving):
    cap = cv2.VideoCapture(str(ref))
    ok, base = cap.read()
    assert ok
    frames = 180 if moving else 900
    file = out / ("animated-rgb.mkv" if moving else "pointer-rgb.mkv")
    encoder = subprocess.Popen(bench.base+["-f","rawvideo","-pix_fmt","bgr24","-s","1920x1080","-r","30","-i","-",
                            "-c:v","libx264rgb","-qp","0","-preset","medium","-threads","6","-g","1800",str(file)],stdin=subprocess.PIPE)
    total = 0
    original = 0
    prev = None
    with encoder.stdin as stream:
        for i in range(frames):
            if moving and i:
                ok, frame = cap.read()
                assert ok
            else:
                frame = base.copy()
                if not moving:
                    x, y = 200 + i % 540, 120 + int(100*np.sin(i/50))
                    cv2.fillConvexPoly(frame,np.array([[x,y],[x+4,y+20],[x+15,y+15]]),(19,19,19))
            stream.write(frame.tobytes())
            original = zlib.crc32(frame, original)
            if prev is None:
                patch = zlib.compress(frame.tobytes(), 5)
                total = len(patch)+24
                first = total
                restored = np.frombuffer(zlib.decompress(patch),np.uint8).reshape(frame.shape).copy()
            else:
                x,y,w,h=cv2.boundingRect(cv2.inRange(cv2.absdiff(prev,frame),(0,0,0),(0,0,0)) ^ 255)
                roi = np.s_[y:y+h,x:x+w]
                if w*h:
                    patch = zlib.compress(cv2.bitwise_xor(prev[roi],frame[roi]).tobytes(), 5)
                    total += len(patch)+24
                    restored[roi] ^= np.frombuffer(zlib.decompress(patch),np.uint8).reshape(h,w,3)
                else:
                    total += 8
            assert np.array_equal(restored,frame)
            prev=frame
    cap.release()
    assert encoder.wait()==0
    decoded=cv2.VideoCapture(str(file))
    checksum=0
    count=0
    while True:
        ok, frame=decoded.read()
        if not ok: break
        count += 1
        checksum=zlib.crc32(frame, checksum)
    decoded.release()
    assert count==frames and checksum==original, (count,frames,checksum,original)
    row = ["moving" if moving else "cursor",frames,first,total,round(total*30/frames/1000,3),file.stat().st_size,round(file.stat().st_size*30/frames/1000,3)]
    print(row,flush=True)
    return row

with (out/"lossless.csv").open("w",newline="",encoding="utf8") as f:
    writer=csv.writer(f)
    writer.writerow(["motion","frames","first_zlib_bytes","delta_bytes","delta_kB_s","x264rgb_bytes","x264rgb_kB_s"])
    for moving in (False,True):
        writer.writerow(sparse(moving))
        f.flush()
with (out/"tiny.csv").open("w",newline="",encoding="utf8") as f:
    writer=csv.writer(f)
    writer.writerow(["codec","bytes","kB_s","VMAF","text_SSIM_Y"])
    for codec in ("h264_nvenc","hevc_nvenc","av1_nvenc"):
        path=out/(codec+"-80.mp4")
        bench.run(bench.base+["-i",str(ref),"-an","-c:v",codec,"-preset","p5","-tune","hq","-rc","cbr",
            "-b:v","80k","-maxrate","80k","-bufsize","80k","-g","180",str(path)])
        row=[codec,path.stat().st_size,round(path.stat().st_size/6000,3),*bench.measure(path)]
        print(row,flush=True)
        writer.writerow(row)
