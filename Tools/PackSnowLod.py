"""Package full-detail SPZ v3 leaves and screen/depth-clustered proxies for LCC MobileLOD."""
import argparse
import gzip
import hashlib
import io
import json
import struct
import zipfile
from pathlib import Path

import numpy as np


def pack(source, metadata, output):
    raw = gzip.decompress(source.read_bytes())
    magic, version, count, sh, precision, flags, reserved = struct.unpack_from("<III4B", raw)
    if (magic, version, sh) != (0x5053474e, 3, 0) or len(raw) != 16 + 20 * count:
        raise ValueError("Expected a degree-zero SPZ v3 file")
    channels = []
    offset = 16
    for stride in (9, 1, 3, 3, 4):
        channels.append(np.frombuffer(raw, np.uint8, count * stride, offset).reshape(count, stride))
        offset += count * stride
    packed = channels[0].reshape(-1, 3, 3).astype(np.int32)
    xyz = ((packed[:,:,0] | packed[:,:,1] << 8 | packed[:,:,2] << 16) << 8 >> 8) / (1 << precision)
    z = -xyz[:,2]
    if z.min() <= 0:
        raise ValueError("Expected the snow reconstruction to face -Z")
    pixels = xyz[:,:2] / z[:,None] * 1053.3757
    meta = json.loads(metadata.read_text(encoding="utf8"))
    populations = []
    # Keep the proxy budget roughly constant while preserving more detail on the
    # near snow and street edges. Change sampling density at a depth-bin boundary.
    depth_bin = np.floor(np.log(z) / .12).astype(np.int32)
    coarse_cell = np.where(depth_bin < 14, 8., 12.75)
    archive = io.BytesIO()
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_STORED) as bundle:
        # Each index is independently drawable in LCC 2.3.0's PICO SPZ path.
        for tier, cell in (("coarse", 11), ("medium", 5), ("fine", None)):
            if cell is None:
                payload = source.read_bytes()
                n = count
            else:
                cell_size = coarse_cell[:, None] if tier == "coarse" else cell
                grid = np.column_stack((np.floor(pixels / cell_size), depth_bin)).astype(np.int32)
                _, inverse, weights = np.unique(grid, axis=0, return_inverse=True, return_counts=True)
                inverse = inverse.ravel()
                ranked = np.argsort(inverse, kind="stable")
                representatives = ranked[np.cumsum(weights) - (weights + 1)//2]
                fields = [channel[representatives].copy() for channel in channels]
                for channel in (1, 2):
                    for axis in range(fields[channel].shape[1]):
                        fields[channel][:,axis] = np.rint(np.bincount(inverse, channels[channel][:,axis]) / weights)
                growth = 8 * np.log(weights)
                if tier == "coarse":
                    # Keep the representative's colour at boundaries. A proxy that covers
                    # both colours blurs car silhouettes, dark trunks and bright lamps.
                    variation = np.zeros(len(weights))
                    for axis in range(3):
                        value = channels[2][:,axis].astype(float)
                        mean = np.bincount(inverse, value) / weights
                        variance = np.bincount(inverse, value * value) / weights - mean**2
                        variation = np.maximum(variation, variance)
                    boundary = np.clip((np.sqrt(variation) - 3.0) / 8.0, 0.0, .7)
                    colors = fields[2].astype(float)
                    detail = channels[2][representatives]
                    fields[2] = np.rint(colors + (detail - colors) * (0.65 * boundary[:,None])).astype(np.uint8)
                    growth *= 1.0 - .10 * boundary
                widest = np.argsort(fields[3], axis=1)[:,1:]
                scale = np.take_along_axis(fields[3], widest, axis=1).astype(float)
                np.put_along_axis(fields[3], widest, np.clip(np.rint(scale + growth[:,None]), 0, 255).astype(np.uint8), axis=1)
                n = len(representatives)
                header = struct.pack("<III4B", magic, version, n, sh, precision, flags, reserved)
                payload = gzip.compress(header+b"".join(a.tobytes() for a in fields), compresslevel=5, mtime=0)
            populations.append(n)
            bounds = dict(min=xyz.min(0).tolist(), max=xyz.max(0).tolist())
            filename = "data/3dgs/snow.spz"
            leaf = dict(id="r_0", boundingBox=bounds, childNum=0, child=None,
                        data={"3dgs": dict(name=0,start=0,count=n),"mesh": None,"bvh":None})
            meta["root"].update(boundingBox=bounds, childNum=1, child={"r_0":leaf}, splatFiles=[filename])
            meta.update(name="Snow street " + tier, totalLevels=1, totalSplats=n, lodSplats=[n])
            bundle.writestr(tier+"/"+filename, payload)
            bundle.writestr(tier+"/meta.lcc2",json.dumps(meta, separators=(",",":")))
    assert populations[-1] == count
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(archive.getvalue())
    print("LOD coarse to fine", populations, "archive SHA256", hashlib.sha256(archive.getvalue()).hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("source", "metadata", "output"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    pack(args.source, args.metadata, args.output)
