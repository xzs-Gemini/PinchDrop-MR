"""Bake a measured far-field mesh from the Seam SPZ, retaining exact near splats.

Run with the Stage04A desktop viewer's Python environment.
"""

import argparse
import gzip
import json
import math
import struct
import sys
import uuid
import zipfile
from pathlib import Path

import glfw
import moderngl as gl
import numpy as np
from PIL import Image
from scipy.ndimage import distance_transform_edt, map_coordinates, median_filter
from scipy.spatial.transform import Rotation


def unpack(payload):
    raw = gzip.decompress(payload)
    magic, version, count, sh, precision, _, _ = struct.unpack_from('<III4B', raw)
    strides = (9, 1, 3, 3, 4)
    if (magic, version, sh) != (0x5053474E, 3, 0) or len(raw) != 16 + sum(strides) * count:
        raise ValueError('Expected a degree-zero SPZ v3 file')
    fields, offset = [], 16
    for stride in strides:
        fields.append(np.frombuffer(raw, np.uint8, count * stride, offset).reshape(count, stride))
        offset += count * stride
    packed = fields[0].reshape(-1, 3, 3).astype(np.int32)
    positions = ((packed[:, :, 0] | packed[:, :, 1] << 8 | packed[:, :, 2] << 16) << 8 >> 8) / (1 << precision)
    return raw[:16], fields, positions


def read_cloud(archive, cutoff):
    with zipfile.ZipFile(archive) as bundle:
        meta = json.loads(bundle.read('edges/meta.lcc2'))
        header, fields, positions = unpack(bundle.read('edges/data/3dgs/snow.spz'))
    radius = np.exp(fields[3].max(axis=1).astype(float) / 16 - 10) * 3.33
    distance = np.linalg.norm(positions, axis=1)
    near = distance - radius < cutoff
    azimuth = np.degrees(np.arctan2(positions[:, 0], -positions[:, 2]))
    # The left front join crosses a nearby tree. Preserve its real splat depths
    # and the surrounding overlap across the stereo frusta and lateral motion.
    near |= (azimuth > -49) & (azimuth < -33) & (distance - radius < 11)
    # The front layer supplies the antialiased edges of the original photo mesh.
    near[:11872] = True
    return meta, header, fields, positions, near


def gaussian_data(fields, positions):
    packed = fields[4].copy().view('<u4').ravel()
    largest = packed >> 30
    q = np.zeros((len(packed), 4), np.float32)
    for axis in range(3, -1, -1):
        active = largest != axis
        bits = packed[active]
        q[active, axis] = (bits & 511) * np.where(bits & 512, -1, 1) * (math.sqrt(.5) / 511)
        packed[active] >>= 10
    q[np.arange(len(q)), largest] = np.sqrt(np.maximum(0, 1 - np.sum(q * q, axis=1)))
    # SPZ is Y up, -Z forwards. The reference raster uses image Y down, +Z forwards.
    xyz = (positions * [1, -1, -1]).astype(np.float32)
    scales = np.exp(fields[3].astype(np.float32) / 16 - 10)
    basis = Rotation.from_quat(q * [1, -1, -1, 1]).as_matrix() * scales[:, None, :]
    covariance = basis @ basis.transpose(0, 2, 1)
    data = np.zeros((len(xyz), 4, 4), np.float32)
    data[:, 0, :3] = xyz
    data[:, 1, :3] = np.clip(.5 + .28209479 * (fields[2].astype(float) - 127.5) / (255 * .15), 0, 1)
    data[:, 1, 3] = fields[1][:, 0] / 255
    data[:, 2, :3] = covariance[:, 0, :]
    data[:, 2, 3] = covariance[:, 1, 1]
    data[:, 3, :2] = covariance[:, 1:, 2]
    return xyz, data


class OfflineRaster:
    def __init__(self, viewer, xyz, data):
        sys.path.insert(0, str(viewer))
        from gaussian import PROJECT, SPLAT_VERTEX, SPLAT_FRAGMENT, rotation
        self.rotation = rotation
        self.xyz = xyz
        self.width, self.height = 1504, 2048
        self.focal = 1296
        self.ctx = ctx = gl.create_context(require=430)
        self.source = ctx.buffer(data.tobytes())
        self.projected = ctx.buffer(reserve=len(xyz) * 48)
        self.order = ctx.buffer(reserve=len(xyz) * 4, dynamic=True)
        self.color = ctx.texture((self.width, self.height), 4, dtype='f2')
        self.depth = ctx.texture((self.width, self.height), 4, dtype='f2')
        self.fb = ctx.framebuffer([self.color, self.depth])
        project = PROJECT.replace('vec4(yy,-xy,xx,0)/determinant', 'vec4(vec3(yy,-xy,xx)/determinant, 1.0/p.z)')
        vs = SPLAT_VERTEX.replace('flat out vec4 color;', 'flat out vec4 color; flat out float inverseDepth;')
        vs = vs.replace('color=s.rgba;', 'color=s.rgba; inverseDepth=s.conic.w;')
        fs = SPLAT_FRAGMENT.replace('out vec4 fragment;',
            'flat in float inverseDepth; layout(location=0) out vec4 fragment; layout(location=1) out vec4 depth;')
        fs = fs.replace('fragment=vec4(color.rgb*alpha,alpha);',
            'fragment=vec4(color.rgb*alpha,alpha); depth=vec4(inverseDepth*alpha,0,0,alpha);')
        self.compute = ctx.compute_shader(project)
        self.compute['count'] = len(xyz)
        self.compute['intr'] = (self.focal, self.focal, self.width / 2, self.height / 2)
        self.compute['resolution'] = (self.width, self.height)
        self.compute['eye'] = (0, 0, 0)
        program = ctx.program(vertex_shader=vs, fragment_shader=fs)
        program['resolution'] = (self.width, self.height)
        self.draw = ctx.vertex_array(program, [])

    def render(self, yaw):
        ctx = self.ctx
        view = self.rotation(yaw, 0)
        order = np.argsort(-(self.xyz @ view[:, 2]), kind='stable').astype(np.uint32)
        self.order.write(order.tobytes())
        self.source.bind_to_storage_buffer(0)
        self.projected.bind_to_storage_buffer(1)
        self.order.bind_to_storage_buffer(2)
        self.compute['view'].write(view.tobytes())
        self.compute.run(group_x=(len(order) + 127) // 128)
        ctx.memory_barrier(gl.SHADER_STORAGE_BARRIER_BIT)
        self.fb.use()
        self.fb.clear(0, 0, 0, 0)
        ctx.enable(gl.BLEND)
        ctx.blend_func = (gl.ONE, gl.ONE_MINUS_SRC_ALPHA)
        self.draw.render(gl.TRIANGLE_STRIP, vertices=4, instances=len(order))
        shape = (self.height, self.width, 4)
        rgba = np.frombuffer(self.color.read(), dtype=np.float16).reshape(shape)[::-1].astype(np.float32)
        depth = np.frombuffer(self.depth.read(), dtype=np.float16).reshape(shape)[::-1, :, 0].astype(np.float32)
        return rgba, depth


def sample_mesh(raster, yaw, rgba, inv_depth):
    width, height = raster.width, raster.height
    f = raster.focal
    elev, azimuth = np.meshgrid(np.linspace(35, -32, 142), np.linspace(-22.5, 22.5, 95), indexing='ij')
    azimuth, elev = np.radians(azimuth), np.radians(elev)
    x = width / 2 + f * np.tan(azimuth)
    y = height / 2 - f * np.tan(elev) / np.cos(azimuth)
    alpha = rgba[:, :, 3]
    visible = alpha > .012
    if not visible.any():
        return None
    depth = np.divide(alpha, inv_depth, out=np.zeros_like(alpha), where=inv_depth > 1e-5)
    nearest = distance_transform_edt(~visible, return_distances=False, return_indices=True)
    depth = depth[tuple(nearest)]
    metres = np.clip(map_coordinates(depth, (y - .5, x - .5), order=1), 2.5, 185)
    metres = median_filter(metres, size=3)
    rays = np.stack((np.tan(azimuth), np.tan(elev) / np.cos(azimuth), -np.ones_like(x)), axis=-1)
    world = rays * metres[:, :, None]
    angle = math.radians(yaw)
    wx, wz = world[:, :, 0].copy(), world[:, :, 2].copy()
    world[:, :, 0] = wx * math.cos(angle) - wz * math.sin(angle)
    world[:, :, 2] = wx * math.sin(angle) + wz * math.cos(angle)
    return world, x, y


def write_tile(output, tile, neighbours, ra):
    yaw, rgba, world, x, y = tile
    # Neighbouring tiles use a shared position at every longitude boundary.
    for j, edge, neighbor_edge in ((-45, 0, -1), (45, -1, 0)):
        neighbour = neighbours.get(yaw + j)
        if neighbour is not None:
            world[:, edge] = (world[:, edge] + neighbour[:, neighbor_edge]) * .5
    border = 8
    start = max(0, int(x.min()) - border)
    end = min(ra.width, int(x.max()) + border + 1)
    rgba = rgba[:, start:end]
    name = f'Field{yaw + 180:03d}'
    Image.fromarray(np.rint(np.clip(rgba, 0, 1) * 255).astype(np.uint8)).save(output / (name + '.png'), compress_level=4)
    vertices = np.concatenate((world, ((x - start) / (end - start))[:, :, None], (1 - y / ra.height)[:, :, None]), axis=2)
    indices = np.arange(x.size).reshape(x.shape)
    a, b, c, d = (v.ravel() for v in (indices[:-1, :-1], indices[:-1, 1:], indices[1:, :-1], indices[1:, 1:]))
    tris = np.vstack((np.stack((a, b, c), axis=1), np.stack((b, d, c), axis=1)))
    covered = map_coordinates(rgba[:, :, 3], (y - .5, x - start - .5), order=0).reshape(-1) > .005
    keep = covered[tris].any(axis=1)
    data = tris[keep].astype('<i4').tobytes()
    with (output / (name + '.snowmesh')).open('wb') as stream:
        label = name.encode('ascii')
        stream.write(struct.pack('<4I', len(label), x.size, len(data) // 4, 0) + label)
        stream.write(vertices.astype('<f4').tobytes())
        stream.write(data)


def write_near(path, meta, header, fields, near):
    count = int(near.sum())
    payload = header[:8] + struct.pack('<I', count) + header[12:] + b''.join(v[near].tobytes() for v in fields)
    meta.update(totalSplats=count, lodSplats=[count], guid=str(uuid.uuid5(uuid.UUID(meta['guid']), 'near4-left-overlap')))
    meta['root']['child']['r_0']['data']['3dgs']['count'] = count
    with zipfile.ZipFile(path, 'w') as bundle:
        bundle.writestr('edges/meta.lcc2', json.dumps(meta))
        bundle.writestr('edges/data/3dgs/snow.spz', gzip.compress(payload, compresslevel=5, mtime=0))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ('source', 'near_archive', 'output', 'viewer'):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    meta, header, fields, positions, near = read_cloud(args.source, 4)
    write_near(args.near_archive, meta, header, fields, near)
    print(f'{near.sum():,} untouched near splats, {(~near).sum():,} baked far splats', flush=True)
    if not glfw.init():
        raise RuntimeError('OpenGL window initialization failed')
    glfw.window_hint(glfw.VISIBLE, glfw.FALSE)
    glfw.window_hint(glfw.CONTEXT_VERSION_MAJOR, 4)
    glfw.window_hint(glfw.CONTEXT_VERSION_MINOR, 3)
    window = glfw.create_window(320, 240, 'Offline street bake', None, None)
    try:
        if not window:
            raise RuntimeError('Could not create the OpenGL context')
        glfw.make_context_current(window)
        xyz, data = gaussian_data([field[~near] for field in fields], positions[~near])
        renderer = OfflineRaster(args.viewer, xyz, data)
        tiles = []
        for yaw in range(-135, 136, 45):
            rgba, depth = renderer.render(yaw)
            mesh = sample_mesh(renderer, yaw, rgba, depth)
            if mesh is not None:
                tiles.append((yaw, rgba, *mesh))
            print(f'Rendered {yaw:+}° on {renderer.ctx.info["GL_RENDERER"]}', flush=True)
        neighbours = {yaw: world.copy() for yaw, _, world, _, _ in tiles}
        for tile in tiles:
            write_tile(args.output, tile, neighbours, renderer)
    finally:
        glfw.terminate()


if __name__ == '__main__':
    main()
