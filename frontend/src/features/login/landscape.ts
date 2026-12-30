// Geometry for the local viewfinder illustration, unrelated to the owner's library.
type Point = [number, number]
function noise(seed: number) {
  let n = seed
  return () => {
    n = Math.imul(n, 1664525) + 1013904223 >>> 0
    return n / 4294967296
  }
}

function edge(points: Point[], x: number) {
  const end = points.findIndex(([nx]) => nx > x)
  if (end < 1) return points.at(-1)![1]
  const [a, b] = points[end - 1]
  const [c, d] = points[end]
  return b + (d - b) * (x - a) / (c - a)
}

export function ridge(points: Point[], jaggedness: number, seed: number) {
  const rand = noise(seed)
  function subdivide([x, y]: Point, [end, z]: Point, depth: number): string {
    if (end - x < 3) return `L${end} ${z}`
    const mid: Point = [Math.round((x + end) / 2), Math.round((y + z) / 2 + (rand() - .5) * depth)]
    return subdivide([x, y], mid, depth * .67) + subdivide(mid, [end, z], depth * .67)
  }
  return 'M0 730L' + points[0].join(' ') + points.slice(1).map((p, i) => subdivide(points[i], p, jaggedness)).join('') + 'V730Z'
}

export function forest(points: Point[], height: number, seed: number) {
  const rand = noise(seed)
  let path = 'M0 730'
  for (let x = 0; x < 900; x += 2) {
    const y = edge(points, x)
    const h = Math.round(height * (.2 + .8 * rand()))
    const w = Math.max(1, Math.round(h / 6))
    path += `L${x - w} ${Math.round(y)}l${w} -${h}l${w} ${h}`
  }
  return path + 'V730Z'
}

export function reflections() {
  const rand = noise(26)
  let path = ''
  for (let i = 0; i < 160; i++) {
    const y = rand()
    const spread = 22 + y * 105
    const x = 480 + (rand() - .5) * spread * 2
    path += `M${Math.round(x)} ${Math.floor(721 + y * 275)}h${Math.round(3 + rand() * spread * .42)}`
  }
  return path
}

export function trees(seed: number) {
  const rand = noise(seed)
  let path = ''
  for (let j = 0; j < 31; j++) {
    const left = j < 16
    const distance = rand() * (left ? 290 : 244)
    const x = Math.round(left ? distance : 900 - distance)
    const y = Math.round(934 + distance * .56 + rand() * 65)
    const height = Math.round((1 - distance / 430) * (140 + rand() * 202))
    const branch = (n: number) => Math.round(height * .18 * n)
    path += `M${x - 3} 1100V${y - height}h5V1100Z`
    for (let level = 1; level < 20; level++) {
      const t = level / 20
      const top = Math.round(y - height * (1 - t + .1))
      const half = branch(.1 + t * (.45 + rand() * .55))
      path += `M${x} ${top}l-${half} ${half + 10}l${half} -${Math.floor(rand() * half / 2)}Z`
      path += `M${x} ${top}l${half} ${half + 8}l-${half} -${Math.floor(rand() * half / 2)}Z`
    }
  }
  return path
}
