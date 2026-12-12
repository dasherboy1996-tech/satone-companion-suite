const fs = require("node:fs");
const path = require("node:path");
const source = path.resolve(__dirname, "assets");
const bindSlots = new Map([[20, 4], [21, 5], [23, 8], [24, 9]]);
const rig = {
  1: { shin: 8, thigh: 7 },
  "-1": { shin: 4, thigh: 3 },
};

function readPair(name) {
  const mesh = fs.readFileSync(path.join(source, name + ".meshbin"));
  const fit = fs.readFileSync(path.join(source, name + ".fit"));
  let m = 4, f = 1604;
  const parts = [];
  for (let i = 0; i < mesh.readInt32LE(0); i++) {
    const length = mesh[m++];
    const label = mesh.toString("ascii", m, m += length);
    const color = [0, 4, 8].map(j => mesh.readFloatLE(m + j));
    m += 12;
    const count = mesh.readInt32LE(m);
    m += 4;
    const vertices = Array.from({ length: count }, () => {
      const result = [0, 4, 8].map(j => mesh.readFloatLE(m + j));
      m += 12;
      return result;
    });
    const skin = Array.from({ length: count }, () => {
      const result = [0, 1, 2, 3].map(j => [
        fit.readInt32LE(f + 4 * j), fit.readFloatLE(f + 16 + 4 * j),
      ]);
      f += 32;
      return result;
    });
    const indexCount = mesh.readInt32LE(m);
    m += 4;
    const indices = Array.from({ length: indexCount }, () => {
      const result = mesh.readInt32LE(m);
      m += 4;
      return result;
    });
    parts.push({ label, color, vertices, skin, indices });
  }
  if (m !== mesh.length || f !== fit.length) throw new Error("Asset lengths do not match");
  return { parts, bind: fit.subarray(0, 1604) };
}

const levels = [
  [.409, .067, -.012, .040, .043], [.440, .067, -.007, .039, .040],
  [.478, .068, .001, .035, .035], [.498, .068, .004, .037, .036],
  [.516, .069, .004, .038, .037], [.548, .070, .001, .039, .039],
  [.600, .071, -.001, .043, .043], [.608,.0712,-.0009,.0436,.0435], [.611,.0713,-.0008,.0438,.0437], [.625,.0717,-.0006,.0449,.0445], [.629,.0719,-.0006,.0452,.0448], [.667, .073, 0, .048, .047],
  [.718, .075, .003, .053, .052], [.770, .078, .005, .056, .055],
  [.811, .079, .007, .055, .053], [.850, .081, .010, .049, .048],
  [.882, .080, .013, .041, .042], [.921, .075, .013, .028, .031],
  [.936, .073, .013, .019, .023],
];
const edgeKey = (a, b) => a < b ? a + "," + b : b + "," + a;

function boundaries(indices) {
  const edges = new Map();
  for (let i = 0; i < indices.length; i += 3) {
    const triangle = indices.slice(i, i + 3);
    for (let j = 0; j < 3; j++) {
      const a = triangle[j], b = triangle[(j + 1) % 3], key = edgeKey(a, b);
      if (!edges.has(key)) edges.set(key, { a, b, count: 0, orientation: 0 });
      const edge = edges.get(key);
      edge.count++;
      edge.orientation += a < b ? 1 : -1;
    }
  }
  for (const e of edges.values()) {
    if (e.count > 2 || (e.count === 2 && e.orientation !== 0))
      throw new Error("Inconsistent triangle winding");
  }
  return [...edges.values()].filter(e => e.count === 1);
}

function smooth(a, b, x) {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
}

function extendFoot(part, cuff, white) {
  const side = part.label.startsWith("R") ? 1 : -1;
  const { shin, thigh } = rig[side];
  const positions = [], skin = [], indices = [], remap = new Map();
  for (let i = 0; i < part.indices.length; i += 3) {
    const face = part.indices.slice(i, i + 3);
    if (face.some(j => part.vertices[j][1] > .375)) continue;
    for (const j of face) {
      if (!remap.has(j)) {
        remap.set(j, positions.length);
        positions.push(part.vertices[j]);
        skin.push(part.skin[j].map(([id, w]) => [w ? bindSlots.get(id) : 0, w]));
      }
      indices.push(remap.get(j));
    }
  }
  const open = boundaries(indices);
  const next = new Map(open.map(({ a, b }) => [a, b]));
  const start = open[0].a, rim = [start];
  for (let v = next.get(start); v !== start; v = next.get(v)) {
    if (v === undefined || rim.length >= open.length) throw new Error("Broken calf rim");
    rim.push(v);
  }
  if (rim.length !== open.length) throw new Error("More than one open rim");

  const theta = rim.map(i => Math.atan2(positions[i][2] + .014, Math.abs(positions[i][0]) - .0673));
  const a = theta[0];
  const direction = Math.sign(theta.slice(1).reduce((total, angle, i) => {
    const delta = angle - theta[i];
    return total + Math.atan2(Math.sin(delta), Math.cos(delta));
  }, 0));
  let last = rim;
  for (const [j, [y, x, z, rx, rz]] of (cuff ? levels.slice(0, 4) : levels).entries()) {
    const row = rim.map((vertex, k) => {
      const angle = a + direction * k * 2 * Math.PI / rim.length;
      const old = positions[vertex];
      const t = j === 0 ? .35 : 1;
      const xz = [side * (x + rx * Math.cos(angle)), z + rz * Math.sin(angle)];
      const index = positions.length;
      positions.push([old[0] * (1 - t) + xz[0] * t, y, old[2] * (1 - t) + xz[1] * t]);
      const underKnee = 1 - smooth(.449, .550, y);
      const hip = smooth(.867, 1, y);
      skin.push([[shin, underKnee * (1 - hip)], [thigh, (1 - underKnee) * (1 - hip)], [0, hip], [0, 0]]
        .sort((left, right) => right[1] - left[1]));
      return index;
    });
    for (let k = 0; k < row.length; k++) {
      const n = (k + 1) % row.length;
      indices.push(last[n], last[k], row[k], last[n], row[k], row[n]);
    }
    last = row;
  }
  const top = positions.length;
  positions.push(last.reduce((center, index) =>
    center.map((value, k) => value + positions[index][k] / last.length), [0, 0, 0]));
  skin.push(skin[last[0]]);
  for (let k = 0; k < last.length; k++) indices.push(last[(k + 1) % last.length], last[k], top);
  if (boundaries(indices).length !== 0) throw new Error("Foot and leg are not a closed mesh");
  if (skin.some(w => w.some(([id]) => id === undefined))) throw new Error("Unmapped bone");
  return { vertices: positions, skin, indices, color: white ? [.88, .87, .84] : part.color };
}

const whiteColor = [.985, .986, .990];
const whiteFootLevels = [
  // Height, foot centre X, centre Z, width radius and length radius.
  [.001, .066, .083, .028, .095], [.003, .066, .084, .036, .111],
  [.008, .066, .085, .039, .117], [.014, .066, .084, .039, .116],
  [.019, .066, .080, .037, .109], [.024, .066, .063, .035, .092],
  [.029, .066, .046, .031, .076], [.036, .065, .039, .030, .069],
  [.045, .065, .029, .029, .058], [.057, .065, .019, .029, .047],
  [.070, .065, .013, .029, .041], [.084, .064, .006, .028, .032],
  [.097, .064, .003, .026, .028], [.112, .064, .001, .024, .026],
  [.140, .065, 0, .023, .026], [.180, .066, -.002, .026, .029],
  [.220, .067, -.005, .029, .032], [.280, .067, -.009, .034, .037],
  [.340, .067, -.013, .039, .042], [.387, .067, -.013, .040, .043],
];

// Additional rings let the ribbed cuffs and folds follow the same shin as the hosiery.
for (let mm = 32; mm < 387; mm += 2) {
  const y = mm / 1000;
  const at = whiteFootLevels.findIndex(row => row[0] >= y);
  const low = whiteFootLevels[at - 1], high = whiteFootLevels[at];
  if (Math.min(high[0] - y, y - low[0]) < .001) continue;
  whiteFootLevels.splice(at, 0, low.map((value, i) =>
    value + (high[i] - value) * (y - low[0]) / (high[0] - low[0])));
}
function makeWhiteFoot(side, end) {
  const { shin, thigh } = rig[side], foot = shin + 1;
  const rows = whiteFootLevels.concat(end === "shoe" ? [] : end === "cuff" ? levels.slice(0, 4) : levels);
  const vertices = [], skin = [], indices = [];
  const width = 64;
  const addFace = (a, b, c) => indices.push(...(side === 1 ? [a, b, c] : [a, c, b]));
  for (const [row, [y, cx, cz, rx, rz]] of rows.entries()) {
    const power = .78 + .22 * smooth(.015, .075, y);
    const profile = value => Math.sign(value) * Math.pow(Math.abs(value), power);
    for (let i = 0; i < width; i++) {
      const angle = i * 2 * Math.PI / width;
      const z = cz + rz * profile(Math.cos(angle));
      vertices.push([side * (cx + rx * profile(Math.sin(angle))), y, z]);
      const fromFoot = 1 - smooth(.038, .102, y - .12 * Math.max(0, z));
      const fromThigh = smooth(.449, .550, y);
      const fromHip = smooth(.867, 1, y);
      skin.push([[foot, fromFoot], [shin, (1 - fromFoot) * (1 - fromThigh)],
        [thigh, fromThigh * (1 - fromHip)], [0, fromHip]].sort((a, b) => b[1] - a[1]));
      if (row) {
        const a = (row - 1) * width + i, b = (row - 1) * width + (i + 1) % width;
        addFace(a, b, b + width);
        addFace(a, b + width, a + width);
      }
    }
  }
  for (const top of [false, true]) {
    const row = top ? rows.length - 1 : 0;
    const [y, x, z] = rows[row], center = vertices.length;
    vertices.push([side * x, y, z]);
    skin.push(skin[row * width]);
    for (let i = 0; i < width; i++) {
      const a = row * width + i, b = row * width + (i + 1) % width;
      if (top) addFace(center, a, b);
      else addFace(center, b, a);
    }
  }
  if (boundaries(indices).length) throw new Error("Open stocking surface");
  return { vertices, skin, indices, color: whiteColor };
}

function floats(values) {
  const b = Buffer.alloc(values.length * 4);
  values.forEach((x, i) => b.writeFloatLE(x, i * 4));
  return b;
}
function ints(values) {
  const b = Buffer.alloc(values.length * 4);
  values.forEach((x, i) => b.writeInt32LE(x, i * 4));
  return b;
}
function labeled(label) {
  const b = Buffer.from(label, "ascii");
  return Buffer.concat([Buffer.from([b.length]), b]);
}
function normals(vertices, indices) {
  const accum = vertices.map(() => [0, 0, 0]);
  for (let i = 0; i < indices.length; i += 3) {
    const face = indices.slice(i, i + 3);
    const [a, b, c] = face.map(j => vertices[j]);
    const u = b.map((x, j) => x - a[j]), v = c.map((x, j) => x - a[j]);
    const cross = u.map((_, j) => u[(j + 1) % 3] * v[(j + 2) % 3] - u[(j + 2) % 3] * v[(j + 1) % 3]);
    for (const j of face) for (let k = 0; k < 3; k++) accum[j][k] += cross[k];
  }
  return accum.flatMap(n => {
    const length = Math.hypot(...n);
    if (!length) throw new Error("Unusable vertex normal");
    return n.map(x => x / length);
  });
}

const bare = readPair("Barefoot");
const feet = bare.parts.filter(p => p.label.endsWith("_Bare_foot"));
for (const cuff of [false, true]) for (const white of [false, true]) {
  const file = (cuff ? "Cuff" : "Leg") + (white ? "White" : "ContinuousBare");
  const sections = feet.map(part => {
    const side = part.label.startsWith("R") ? 1 : -1;
    const { vertices, indices, skin, color } = white ?
      makeWhiteFoot(side, cuff ? "cuff" : "leg") : extendFoot(part, cuff, false);
    return Buffer.concat([
      labeled(white ? "Ivory hosiery" : "Bare skin"), floats(color), ints([vertices.length, indices.length]),
      floats(vertices.flat()), floats(normals(vertices, indices)), Buffer.from(skin.flatMap(w => w.map(([id]) => id))),
      floats(skin.flatMap(w => w.map(([, weight]) => weight))), ints(indices),
    ]);
  });
  fs.writeFileSync(path.join(__dirname, file + ".bin"), Buffer.concat([Buffer.from("SSH1"), ints([sections.length]), ...sections]));
  console.log(file + ": both surfaces are closed");
}

function writePair(output, asset, sandals) {
  const parts = asset.parts.filter(p => !p.label.includes("_Nail_"));
  const mesh = [ints([parts.length])], fit = [asset.bind];
  for (const part of parts) {
    const foot = part.label.endsWith("_Bare_foot");
    const label = foot ? part.label.replace("Bare_foot", "White_hosiery") : part.label;
    const shape = foot ? makeWhiteFoot(label.startsWith("R") ? 1 : -1, "shoe") : part;
    const color = shape.color;
    const vertices = shape.vertices.map(([x, y, z]) => {
      if (!sandals || foot || !/strap|buckle/i.test(label)) return [x, y, z];
      const side = Math.sign(x);
      const width = /toe/i.test(label) ? 1.035 : 1.048;
      return [side * (.065 + (Math.abs(x) - .065) * width), y + (.0009 * smooth(.002, .024, y)), z];
    });
    mesh.push(labeled(label), floats(color), ints([vertices.length]), floats(vertices.flat()),
      ints([shape.indices.length]), ints(shape.indices));
    const originalSlots = new Map([...bindSlots].map(([from, to]) => [to, from]));
    for (const weights of shape.skin) {
      const slots = weights.map(([id, value]) => foot ? (value === 0 ? 0 : originalSlots.get(id)) : id);
      if (slots.some(id => id === undefined)) throw new Error("Unexpected shoe bone influence");
      fit.push(ints(slots), floats(weights.map(w => w[1])));
    }
  }
  fs.writeFileSync(path.join(__dirname, output + ".meshbin"), Buffer.concat(mesh));
  fs.writeFileSync(path.join(__dirname, output + ".fit"), Buffer.concat(fit));
}
writePair("WhiteStockings", bare, false);
writePair("SandalsWhite", readPair("Sandals"), true);
