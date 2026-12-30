<script lang="ts">
  import { forest, reflections, ridge, trees } from './landscape'
</script>

<div class="landscape" aria-hidden="true">
  <svg class="art" viewBox="0 0 900 1080" preserveAspectRatio="xMidYMid slice" xmlns="http://www.w3.org/2000/svg">
    <defs>
      <linearGradient id="sky" x2="0" y2="1">
        <stop stop-color="#293e51" />
        <stop offset=".3" stop-color="#749899" />
        <stop offset=".61" stop-color="#dbbea1" />
        <stop offset=".84" stop-color="#f8a46f" />
        <stop offset="1" stop-color="#ec785c" />
      </linearGradient>
      <radialGradient id="flare">
        <stop stop-color="#ffebae" stop-opacity=".95" />
        <stop offset=".43" stop-color="#ffcb8f" stop-opacity=".6" />
        <stop offset="1" stop-color="#ffc799" stop-opacity="0" />
      </radialGradient>
      <linearGradient id="peaks" x2=".15" y2="1">
        <stop stop-color="#7f6965" />
        <stop offset=".65" stop-color="#ab7f76" />
        <stop offset="1" stop-color="#edaa81" />
      </linearGradient>
      <linearGradient id="shadows" x2=".24" y2="1">
        <stop stop-color="#41515a" />
        <stop offset="1" stop-color="#ab827c" />
      </linearGradient>
      <linearGradient id="light" x2="0" y2="1">
        <stop stop-color="#f6af83" />
        <stop offset="1" stop-color="#ab7871" stop-opacity=".1" />
      </linearGradient>
      <linearGradient id="haze" x2="0" y2="1">
        <stop stop-color="#ffc395" stop-opacity="0" />
        <stop offset=".72" stop-color="#ffc395" stop-opacity=".4" />
        <stop offset="1" stop-color="#ffc499" stop-opacity="0" />
      </linearGradient>
      <linearGradient id="lake" x2="0" y2="1">
        <stop stop-color="#ebb48f" />
        <stop offset=".26" stop-color="#be8f7e" />
        <stop offset=".77" stop-color="#547077" />
        <stop offset="1" stop-color="#274751" />
      </linearGradient>
      <linearGradient id="sides" x2="1" y2="0">
        <stop stop-color="#0d2232" stop-opacity=".3" />
        <stop offset=".5" stop-color="#ffc492" stop-opacity="0" />
        <stop offset="1" stop-color="#172638" stop-opacity=".2" />
      </linearGradient>
      <linearGradient id="shade" x2="0" y2="1">
        <stop stop-color="#122335" stop-opacity=".38" />
        <stop offset=".3" stop-color="#ffffff" stop-opacity="0" />
        <stop offset=".65" stop-color="#ffc899" stop-opacity="0" />
        <stop offset="1" stop-color="#08161e" stop-opacity=".8" />
      </linearGradient>
      <filter id="grain" x="0" y="0" width="100%" height="100%">
        <feTurbulence type="fractalNoise" baseFrequency=".64" numOctaves="3" stitchTiles="stitch" />
        <feColorMatrix type="saturate" values="0" />
      </filter>
      <clipPath id="upper"><path d="M0 0H900V720H0Z" /></clipPath>
      <g id="ranges" clip-path="url(#upper)">
        <path fill="url(#peaks)" d={ridge([[0,430],[80,376],[138,443],[220,405],[268,463],[333,414],[411,478],[476,450],[551,498],[609,442],[649,464],[735,333],[798,414],[861,382],[900,414]], 28, 8)} />
        <path fill="url(#light)" d="m735 333-13 57-28 4 25 4-64 70-6-4 42-69zm-402 81-22 60-27-6 28-23-44 18 42-42z" />
        <path fill="url(#haze)" d="M0 414H900V604H0Z" />
        <path fill="url(#shadows)" d={ridge([[0,353],[42,389],[80,369],[118,404],[194,311],[242,393],[286,426],[345,531],[410,545],[488,581],[615,569],[696,504],[777,466],[836,397],[900,325]], 32, 1)} />
        <path fill="url(#light)" d="m194 311-20 61 19-17-2 24-54 93 52-57 14-50 37 83 105 83-59-105-44-33zm706 14-55 144 6-37-74 34z" />
        <path fill="#f3be95" opacity=".8" d="m193 313-8 22-4 4 2-8-27 28 8-11zm0 2 13 24 11 8 6 14-11-8-8-10 4 16-9-11zm543 20-26 34 14-7-2 6 8-10zm2 3 19 25-12-10-4 2z" />
        <path fill="url(#haze)" d="M0 452H900V633H0Z" />
        <path fill="#535967" d={ridge([[0,470],[36,484],[90,447],[136,481],[194,504],[258,569],[364,596],[461,635],[582,581],[635,575],[721,491],[764,503],[831,440],[900,459]], 22, 18)} />
        <path fill="url(#haze)" d="M0 512H900V683H0Z" />
        <path fill="#445261" d={forest([[0,474],[90,512],[182,538],[262,580],[329,597],[433,651],[563,674],[707,560],[810,567],[900,530]], 8, 29)} />
        <path fill="#344754" d={forest([[0,573],[129,584],[233,648],[394,683],[543,643],[598,592],[703,585],[781,549],[900,492]], 13, 9)} />
        <path fill="url(#haze)" opacity=".72" d="M0 578H900V722H0Z" />
        <path fill="#263e47" d={forest([[0,562],[95,586],[217,664],[335,669],[393,691],[521,716],[692,649],[759,599],[900,572]], 26, 14)} />
        <path fill="#17303a" d={forest([[0,614],[137,675],[201,683],[256,711],[454,725],[555,718],[638,698],[774,671],[900,605]], 30, 82)} />
      </g>
    </defs>
    <rect width="900" height="730" fill="url(#sky)" />
    <circle cx="488" cy="432" r="362" fill="url(#flare)" />
    <path d="M57 330q220-70 360-31l-87 4 25 5-147 5 15 7-178 12ZM839 268q-80-15-160 11l-80 15 138-1-35-5zM222 221q128-12 210 11l-155-3Z" fill="#ffcfac" opacity=".18" />
    <circle cx="488" cy="390" r="48" fill="#fff5c8" />
    <path d="M329 384q104-17 215 5l-112-2 35 6-72-9ZM680 390l-54 12 23 2-116 5 32-6-113 3z" fill="#edb585" opacity=".5" />
    <path d="M310 245q8-2 12 4 3-8 10-10m4 10q5-1 9 2 4-5 8-6m-61 20q4-1 7 3 3-5 7-6" fill="none" stroke="#30414a" stroke-width="2.4" stroke-linecap="round" />
    <use href="#ranges" />
    <path fill="url(#lake)" d="M0 720H900V1080H0Z" />
    <use href="#ranges" transform="translate(0 1368) scale(1 -.9)" opacity=".58" />
    <path d={reflections()} stroke="#ffe0a6" stroke-width="1.8" opacity=".65" />
    <path d="M0 725h325m-135 7h177m-64 15h83m-335 29h248m32-8h57m177-33h176m-64 12h310m-150 17H593m-65 81h241M20 891h409m132-10h322M62 805h309m319 4h121" stroke="#ffe6bf" opacity=".33" />
    <path d="M0 851q122 109 254 163l128 66H0Zm900-42-125 136-164 135h289Z" fill="#0c202a" />
    <path d={trees(7)} fill="#0d2028" />
    <path d="M0 0H900V1080H0Z" fill="url(#sides)" />
    <path d="M0 0H900V1080H0Z" fill="url(#shade)" />
    <rect width="900" height="1080" opacity=".16" style="mix-blend-mode:overlay" filter="url(#grain)" />
  </svg>

  <div class="finder">
    <i></i><i></i><i></i><i></i>
    <div class="meter">
      <span>−</span>
      <svg viewBox="0 0 114 20" fill="none">
        <path d="M1 6v8m8-6v4m8-4v4m8-4v4m8-6v8m8-6v4m8-4v4m16-4v4m8-4v4m8-6v8m8-6v4m8-4v4m8-4v4m8-6v8" stroke="currentColor" />
        <path d="M57 3v14" stroke="var(--accent)" stroke-width="2"/>
      </svg>
      <span>+</span>
    </div>
  </div>
</div>

<style>
  .landscape { position: relative; min-width: 0; border-radius: 17px; overflow: hidden; background: #47606b; }
  .art { position: absolute; width: 100%; height: 100%; display: block; }
  .finder { position: absolute; inset: clamp(24px, 3.2vw, 52px); color: #fffce9ae; }
  .finder i { position: absolute; width: 28px; height: 28px; border: 0 solid currentColor; }
  .finder i:first-child { top: 0; left: 0; border-top-width: 2px; border-left-width: 2px; }
  .finder i:nth-child(2) { top: 0; right: 0; border-top-width: 2px; border-right-width: 2px; }
  .finder i:nth-child(3) { bottom: 0; left: 0; border-bottom-width: 2px; border-left-width: 2px; }
  .finder i:nth-child(4) { bottom: 0; right: 0; border-bottom-width: 2px; border-right-width: 2px; }
  .meter { position: absolute; bottom: -7px; inset-inline: 0; display: flex; justify-content: center; align-items: center; gap: 8px; font: 14px var(--mono); }
  .meter svg { width: 114px; }
  @media (max-width: 760px) {
    .landscape { border-radius: 12px; }
    .finder i { width: 18px; height: 18px; }
    .finder { inset: 18px; }
    .meter { display: none; }
  }
</style>
