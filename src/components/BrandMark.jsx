/** Shared vector mark: stays visible without image downloads or decorative CSS. */
export default function BrandMark({ size = 36 }) {
  return <svg className="brand-mark" width={size} height={size} viewBox="0 0 40 40" aria-hidden="true" focusable="false">
    <rect x="1" y="1" width="38" height="38" rx="11" fill="#e1efda" />
    <path fill="#226044" d="M9 17c7-1 12 3 12 9-7 1-12-3-12-9Z" />
    <path fill="#408357" d="M20 22c-1-8 4-13 13-14 0 8-5 14-13 14Z" />
    <path fill="none" stroke="#226044" strokeWidth="2" strokeLinecap="round" d="M20 31v-7c0-4 2-7 5-10M9 32c6-4 15-5 22-2" />
  </svg>
}
