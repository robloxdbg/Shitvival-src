"use strict";
// Native GeometryGenerator uses the shipped head mesh for built-in Head geometry.
// Resolve geometry before applying SpecialMesh parameters, even with no MeshId.
module.exports = async function legacyHead(mesh, {loadMesh, builtin, loadImage, tintMesh, size = [2, 1, 1]}) {
  const p = mesh.props;
  let geometry;
  if (p.MeshId && String(p.MeshId) !== "0") geometry = await loadMesh(p.MeshId);
  else if (p.MeshType === 0) geometry = await builtin("heads/head.mesh");
  else return null;
  let scale = p.Scale || [1, 1, 1];
  if (!(p.MeshId && String(p.MeshId) !== "0") && p.MeshType === 0) {
    // 0.735 Graphics::getMeshScale, 0x1050ad4bb..0x1050ad507.
    // Head geometry is rotationally symmetric: the smaller X/Z extent sets
    // both radial axes. The shipped [1.25,1.25,1.25] mesh on a [2,1,1]
    // head therefore resolves to [1,1,1], rather than enlarging it by 25%.
    const f = Math.fround, radial = Math.min(f(f(size[0]) * f(scale[0])), f(f(size[2]) * f(scale[2])));
    const r = f(radial * f(.8)), y = f(f(f(size[1]) * f(scale[1])) * f(.8));
    // addFileMesh's Head branch preserves cap curvature and source normals:
    // radial scale on all axes, plus a signed cap offset on Y.
    const positions = new Float32Array(geometry.positions.length), stretch = f(f(y - r) * .625);
    for (let i = 0; i < positions.length; i += 3) {
      positions[i] = geometry.positions[i] * r;
      positions[i + 1] = f(geometry.positions[i + 1] * r) + (geometry.positions[i + 1] > 0 ? stretch : -stretch);
      positions[i + 2] = geometry.positions[i + 2] * r;
    }
    geometry = { ...geometry, positions };
    scale = [1, 1, 1];
  }
  return {
    mesh: tintMesh(geometry, p.VertexColor),
    scale,
    offset: p.Offset || [0, 0, 0],
    texture: p.TextureId ? await loadImage(p.TextureId) : null,
  };
};
