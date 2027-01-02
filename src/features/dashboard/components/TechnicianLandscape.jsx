export default function TechnicianLandscape() {
  return <svg className="tech-landscape" viewBox="0 0 600 240" preserveAspectRatio="xMaxYMax slice" aria-hidden="true">
    <defs>
      <linearGradient id="techSky"><stop stopColor="#174f40" /><stop offset="1" stopColor="#70af8f" /></linearGradient>
      <linearGradient id="techFade"><stop stopColor="#174f40" /><stop offset=".6" stopColor="#174f40" stopOpacity="0" /></linearGradient>
    </defs>
    <path fill="url(#techSky)" d="M0 0h600v240H0z" />
    <circle cx="453" cy="84" r="65" fill="#edf0b0" opacity=".13" />
    <circle cx="453" cy="84" r="39" fill="#ffe1a0" />
    <path fill="#80b795" d="M0 124Q60 37 191 96T390 108Q455 83 496 105Q541 51 600 60V240H0Z" />
    <path fill="#458a71" d="M0 88Q93 65 208 117T435 124Q507 93 600 111V240H0Z" />
    <path fill="#b5d67e" d="M0 133Q147 104 290 140T600 120V240H0Z" />
    <g fill="#165d4d">
      {[255, 285, 482, 504, 567].map((x, i) => <g key={x} transform={`translate(${x} ${i < 2 ? 145 : 150})`}>
        <path d="M-2 0v-20h4V0z" /><ellipse cy="-33" rx="10" ry={i % 2 ? 22 : 31} />
      </g>)}
    </g>
    <g transform="translate(339 96)">
      <path fill="#fff1c6" d="M0 27 28 0l28 27v35H0z" />
      <path fill="#d1c699" d="M56 27h65v35H56z" />
      <path fill="#225647" d="M-7 29 26-3h72l31 32H54L27 4 0 29z" />
      <path fill="#39775d" d="M14 62V36h27v26zM23 19h9v9h-9zM68 37h14v12H68zM94 37h14v12H94z" />
    </g>
    <path fill="#80b965" d="M0 160Q196 126 343 153T600 138V240H0Z" />
    <path fill="#e3d889" d="M0 198Q247 132 402 172T600 177V240H0Z" />
    <path fill="#46945f" d="M0 205Q203 137 396 182T600 193V240H0Z" />
    <path fill="#24765b" d="M219 240Q380 156 600 155V240Z" />
    <path stroke="#7eb769" strokeWidth="7" fill="none" d="M321 245Q436 174 601 166M416 245Q498 188 606 182M506 246Q556 207 608 202" />
    <path stroke="#e7f5cf" strokeWidth="2" fill="none" strokeLinecap="round" d="M293 57q9-2 14 5 4-9 13-9m9-18q6 0 10 4 4-7 10-7m175 11q7-2 12 4 3-7 11-8" />
    <path fill="url(#techFade)" d="M0 0h600v240H0z" />
  </svg>
}
