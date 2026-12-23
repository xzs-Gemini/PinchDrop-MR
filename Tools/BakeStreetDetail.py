"""Bake mobile street surfaces and an LCC dataset for their depth discontinuities.

Run with the pipeline Python. Pass the normal SnowStreet.lccpack, the Expanded C
anchor PNG and the Unity project path. The full SPZ stays in the original pack.
"""
import argparse
import gzip
import json
import math
import shutil
import struct
import zipfile
from pathlib import Path

import cv2
import numpy as np
from scipy.ndimage import distance_transform_edt


def plant_street_trees(rgb, art):
    # Mask the observed multi-stem tree. The loose polygon seeds GrabCut around
    # the crown while the narrow base avoids carrying the façade into the cutout.
    polygon = np.array([(49,182),(80,149),(103,106),(136,83),(178,69),(214,76),
                        (239,57),(269,75),(293,66),(318,98),(337,113),(351,130),
                        (372,151),(383,180),(393,199),(378,221),(364,240),
                        (320,252),(295,258),(267,274),(250,294),(217,295),
                        (201,277),(180,263),(162,249),(128,232),(100,222),(74,211)]) * 2
    crop = rgb[100:602, 84:796].copy()
    shape = np.zeros(crop.shape[:2],np.uint8)
    cv2.fillPoly(shape,[polygon-[84,100]],1)
    radius = np.ones((13,13),np.uint8)
    labels = np.where(cv2.dilate(shape,radius), cv2.GC_PR_BGD, cv2.GC_BGD).astype(np.uint8)
    labels[shape > 0] = cv2.GC_PR_FGD
    labels[cv2.erode(shape, np.ones((41,41),np.uint8)) > 0] = cv2.GC_FGD
    cv2.setRNGSeed(1)
    cv2.grabCut(crop,labels,None,np.zeros((1,65)),np.zeros((1,65)),4,cv2.GC_INIT_WITH_MASK)
    alpha = cv2.GaussianBlur(((labels & 1)*255).astype(np.uint8),(3,3),.7)
    cv2.imencode(".png",np.dstack((crop,alpha)))[1].tofile(art/"StreetTree.png")
    # A curved crown and the narrower forked base occupy different depths.
    # All plantings share a trunk-foot pivot and face the entrance only at bake time.
    vertices, indices = [], []
    for yaw, radius, height, flip in [(-61,10.4,2.6,1),(68,11.4,2.9,-1),
                                     (-105,12.4,2.2,-1),(113,11.9,2.5,1),
                                     (-137,13.2,3.1,1),(142,13.7,2.8,-1)]:
        first = len(vertices)
        angle = math.radians(yaw)
        forward = np.array([math.sin(angle), math.cos(angle)])
        across = np.array([math.cos(angle), -math.sin(angle)])
        for j in range(17):
            v = j/16
            for i in range(23):
                u = i/22
                offset = flip * (u-.54)*height*crop.shape[1]/crop.shape[0]
                bulge = .75*math.sin(math.pi*u)*math.sin(math.pi*v)
                x,z = (radius-bulge)*forward + offset*across
                vertices.append(struct.pack("<5f4B", x, -1.62+(v-.024)*height, z, u, v, 255,255,255,255))
        for j in range(16):
            for i in range(22):
                a = first + j*23+i
                indices.extend((a,a+1,a+23,a+23,a+1,a+24))
    with (art/"Side_StreetTree.snowmesh").open("wb") as out:
        key = b"StreetTree"
        out.write(struct.pack("<4I",len(key),len(vertices),len(indices),1)+key)
        out.writelines(vertices)
        out.write(np.asarray(indices,dtype="<i4").tobytes())


def read_tier(bundle, tier):
    raw = gzip.decompress(bundle.read(f"{tier}/data/3dgs/snow.spz"))
    header = list(struct.unpack_from("<III4B", raw))
    count = header[2]
    fields = []
    offset = 16
    for stride in (9, 1, 3, 3, 4):
        fields.append(np.frombuffer(raw, np.uint8, count * stride, offset).reshape(count, stride))
        offset += count * stride
    assert offset == len(raw) and header[1] == 3 and header[3] == 0
    p = fields[0].reshape(-1, 3, 3).astype(np.int32)
    coord = ((p[:,:,0] | (p[:,:,1] << 8) | (p[:,:,2] << 16)) << 8 >> 8) / (1 << header[4])
    z = -coord[:,2]
    uv = np.column_stack((972.5 + 1053.37575 * coord[:,0]/z, 520 - 1053.37575 * coord[:,1]/z))
    return header, fields, uv, z


def bake(source, photo, project):
    art = project / "Assets/SnowStreet/Spatial"
    art.mkdir(exist_ok=True)
    shutil.copyfile(photo, art / "StreetColour.png")
    width, height = 1945, 1140
    rgb = cv2.imdecode(np.fromfile(photo, np.uint8), cv2.IMREAD_COLOR)
    assert rgb.shape[:2] == (height, width)
    plant_street_trees(rgb, art)
    snow = cv2.cvtColor(rgb[832:976,730:874], cv2.COLOR_BGR2GRAY).astype(np.float32)
    grain = snow - cv2.GaussianBlur(snow,(0,0),5)
    cv2.imencode(".png",np.clip(128+grain*4,0,255).astype(np.uint8))[1].tofile(art/"SnowGrain.png")
    step = 6
    w, h = (int(np.ceil(dim / step)) + 1 for dim in (width, height))
    def cells(uv):
        px, py = np.rint(uv * [(w-1)/width, (h-1)/height]).astype(int).T
        return np.clip(py, 0, h-1) * w + np.clip(px, 0, w-1)

    with zipfile.ZipFile(source) as bundle:
        _, fields, uv, z = read_tier(bundle, "fine")
        cell = cells(uv)
        # Choose the opacity-weighted median visible depth. Ignore the faint,
        # very deep second SHARP layer where the photograph has a solid surface.
        use = fields[1][:,0] > 64
        sort = np.lexsort((z[use], cell[use]))
        ids = np.flatnonzero(use)[sort]
        key, start = np.unique(cell[ids], return_index=True)
        running = np.cumsum(fields[1][ids,0], dtype=np.float64)
        total = np.add.reduceat(fields[1][ids,0].astype(float), start)
        before = running[start] - fields[1][ids[start],0]
        depths = np.zeros(h*w, np.float32)
        depths[key] = z[ids[np.searchsorted(running, before + total * .5)]]
        depths = depths.reshape(h,w)
        depths = cv2.medianBlur(depths[tuple(distance_transform_edt(depths == 0, return_distances=False, return_indices=True))], 3)
        v,u = np.meshgrid(np.linspace(0,height,h), np.linspace(0,width,w), indexing="ij")
        verts = np.stack(((u-972.5)*depths/1053.37575, (520-v)*depths/1053.37575, -depths,
                          u/width, 1-v/height), axis=-1)
        g = np.arange(w*h).reshape(h,w)
        a,b,c,d = (k.ravel() for k in (g[:-1,:-1],g[:-1,1:],g[1:,:-1],g[1:,1:]))
        tris = np.concatenate((np.stack((a,b,c),1), np.stack((b,d,c),1)))
        tri_z = depths.ravel()[tris]
        keep = tri_z.max(1) < tri_z.min(1)*1.14
        # Paint the far surface behind each cut at its own depth. A lateral move
        # can expose this layer through the silhouette, where LCC adds edge splats.
        cut = tris[~keep].ravel()
        rear = verts.reshape(-1,5)[cut].copy()
        rear[:,:3] *= (tri_z[~keep].max(1).repeat(3)/depths.ravel()[cut])[:,None]
        vertices = np.vstack((verts.reshape(-1,5), rear))
        indices = np.r_[np.arange(len(cut))+w*h, tris[keep].ravel()]
        with (art/"Front.snowmesh").open("wb") as out:
            name = b"StreetColour"
            out.write(struct.pack("<4I", len(name), len(vertices), len(indices), 0))
            out.write(name)
            out.write(vertices.astype("<f4").tobytes())
            out.write(indices.astype("<i4").tobytes())

        margins = np.zeros(w*h,np.uint8)
        margins[tris[~keep].ravel()] = 1
        margins = margins.reshape(h,w)
        margins[[0,-1],:] = 1
        margins[:,[0,-1]] = 1
        header, fields, uv, z = read_tier(bundle, "coarse")
        selected = margins.ravel()[cells(uv)] != 0
        uv01 = uv / [width,height]
        edge = np.minimum(uv01,1-uv01)
        ramp = np.clip(np.minimum(edge[:,0]/.055,edge[:,1]/.085),0,1)
        fields[1] = np.rint(fields[1] * (ramp*ramp*(3-2*ramp))[:,None]).astype(np.uint8)
        selected &= fields[1][:,0] > 2
        header[2] = int(selected.sum())
        assert 0 < header[2] < 100000
        payload = struct.pack("<III4B", *header) + b"".join(f[selected].tobytes() for f in fields)
        meta = json.loads(bundle.read("coarse/meta.lcc2"))
        meta.update(name="Snow street depth boundaries", totalSplats=header[2], lodSplats=[header[2]])
        meta["root"]["child"]["r_0"]["data"]["3dgs"]["count"] = header[2]
        with zipfile.ZipFile(project/"Assets/StreamingAssets/StreetEdges.lccpack", "w") as target:
            target.writestr("edges/data/3dgs/snow.spz", gzip.compress(payload, mtime=0))
            target.writestr("edges/meta.lcc2", json.dumps(meta))
        print(f"{keep.sum()} triangles, {keep.mean():.1%} front grid coverage, {header[2]} edge splats")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("source", "photo", "project"):
        parser.add_argument(arg, type=Path)
    bake(**vars(parser.parse_args()))
