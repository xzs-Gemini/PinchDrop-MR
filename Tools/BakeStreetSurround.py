"""blender -b PinchDrop_NearWrap_Stage03.blend -P BakeStreetSurround.py -- <Spatial asset directory>"""
import shutil
import struct
import sys
from pathlib import Path

import bpy
import numpy as np


def bake(destination):
    scene = bpy.data.scenes["02_D_Peripheral_Volumes"]
    surfaces = Path(bpy.data.filepath).parent / "surfaces"
    groups = {}
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        mesh = obj.data
        mesh.calc_loop_triangles()
        texcoords = mesh.uv_layers.active
        for tri in mesh.loop_triangles:
            mat = mesh.materials[tri.material_index]
            tex = next((n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image
                        and (surfaces / n.image.name).exists() and "Source" not in n.image.name), None)
            name = Path(tex.image.name).stem if tex else "Solid"
            if name not in groups:
                groups[name] = ({}, [], [])
                if tex:
                    shutil.copyfile(surfaces / tex.image.name, destination / (name + ".png"))
            lookup, vertices, indices = groups[name]
            color = (255,255,255,255)
            if not tex:
                # Blender stores linear light. The Unity scene uses gamma colour.
                rgb = np.asarray(mat.diffuse_color[:3])
                color = (*np.rint(255*np.where(rgb <= .0031308, 12.92*rgb, 1.055*rgb**(1/2.4)-.055)).astype(int),255)
            for vi, li in zip(tri.vertices, tri.loops):
                uv = tuple(texcoords.data[li].uv) if tex and texcoords else (0., 0.)
                key = (obj.name, vi, uv, color)
                idx = lookup.get(key)
                if idx is None:
                    p = obj.matrix_world @ mesh.vertices[vi].co
                    idx = len(vertices)
                    lookup[key] = idx
                    vertices.append(struct.pack("<5f4B",p.x,p.z-1.62,p.y,*uv,*color))
                indices.append(idx)
    for name, (_, vertices, indices) in groups.items():
        key = name.encode("ascii")
        with (destination / ("Side_" + name + ".snowmesh")).open("wb") as out:
            out.write(struct.pack("<4I", len(key), len(vertices), len(indices), 1))
            out.write(key)
            out.writelines(vertices)
            out.write(np.asarray(indices,dtype="<i4").tobytes())
        print(name, len(vertices), len(indices)//3)


bake(Path(sys.argv[sys.argv.index("--")+1]).resolve())
