// 「星钻圣诞树」上的彩色礼物挂饰：彩色玻璃球，随树身生长出现并轻轻闪烁
import * as THREE from 'three';
import { TREE_BASE_Y, TREE_HEIGHT, TREE_BASE_R } from './config.js';

export function createTreeOrnaments(root) {
  const palette = ['#ff5b7c', '#ffd166', '#5af2b8', '#6fc8ff', '#ff8bd8', '#c38cff', '#ffa25c'];
  const COUNT = 86;
  const pos = new Float32Array(COUNT * 3);
  const col = new Float32Array(COUNT * 3);
  const size = new Float32Array(COUNT);
  const height = new Float32Array(COUNT);
  const phase = new Float32Array(COUNT);
  const c = new THREE.Color();
  for (let i = 0; i < COUNT; i++) {
    const h = 0.05 + Math.pow(Math.random(), 0.86) * 0.86;
    const a = Math.random() * Math.PI * 2;
    const r = ((1 - h) * TREE_BASE_R + 0.2) * (0.94 + Math.random() * 0.08);
    pos[i * 3] = Math.cos(a) * r;
    pos[i * 3 + 1] = TREE_BASE_Y + h * TREE_HEIGHT;
    pos[i * 3 + 2] = Math.sin(a) * r;
    c.set(palette[i % palette.length]);
    col[i * 3] = c.r; col[i * 3 + 1] = c.g; col[i * 3 + 2] = c.b;
    size[i] = i < 28 ? 12.0 + Math.random() * 8.0 : 6.0 + Math.random() * 4.8;
    height[i] = h;
    phase[i] = Math.random() * Math.PI * 2;
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setAttribute('aColor', new THREE.BufferAttribute(col, 3));
  geo.setAttribute('aSize', new THREE.BufferAttribute(size, 1));
  geo.setAttribute('aHeight', new THREE.BufferAttribute(height, 1));
  geo.setAttribute('aPhase', new THREE.BufferAttribute(phase, 1));

  const mat = new THREE.ShaderMaterial({
    uniforms: {
      uTime: { value: 0 },
      uPixelRatio: { value: Math.min(window.devicePixelRatio || 1, 2) },
      uGrow: { value: 0 },
    },
    vertexShader: `
      attribute vec3 aColor;
      attribute float aSize;
      attribute float aHeight;
      attribute float aPhase;
      uniform float uTime;
      uniform float uPixelRatio;
      uniform float uGrow;
      varying vec3 vColor;
      varying float vAlpha;
      void main() {
        vColor = aColor;
        float reveal = smoothstep(aHeight - 0.035, aHeight + 0.02, uGrow);
        float tw = 0.72 + 0.28 * sin(uTime * (1.6 + fract(aPhase) * 1.8) + aPhase);
        vAlpha = reveal * tw;
        vec4 mv = modelViewMatrix * vec4(position, 1.0);
        gl_PointSize = reveal > 0.01 ? clamp(aSize * (0.86 + 0.20 * tw) * uPixelRatio * (26.0 / max(1.0, -mv.z)), 2.0, 24.0) : 0.0;
        gl_Position = projectionMatrix * mv;
      }
    `,
    fragmentShader: `
      varying vec3 vColor;
      varying float vAlpha;
      void main() {
        if (vAlpha < 0.01) discard;
        vec2 uv = gl_PointCoord - 0.5;
        float d = length(uv) * 2.0;
        if (d > 1.0) discard;
        float glow = exp(-d * d * 3.2);
        float core = exp(-d * d * 18.0);
        vec3 col = mix(vColor, vec3(1.0), core * 0.34);
        gl_FragColor = vec4(col * (1.05 + core * 0.25), min(1.0, glow * 1.12) * vAlpha);
      }
    `,
    transparent: true,
    depthWrite: false,
    blending: THREE.AdditiveBlending,
  });
  const points = new THREE.Points(geo, mat);
  points.frustumCulled = false;
  root.add(points);
  return { points, mat };
}
