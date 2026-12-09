import { Button, ConfigProvider, Flex, Typography } from 'antd'
import { useEffect, useRef, useState, useSyncExternalStore } from 'react'
import videoSource from '../../../assets/homepage/smartfarm-fields.mp4'
import posterSource from '../../../assets/homepage/smartfarm-fields-poster.webp'
import ConsultationButton from './ConsultationButton'
import Icon from '../../../shared/components/Icon'

const reducedMotionQuery = '(prefers-reduced-motion: reduce)'

function subscribeToMotionPreference(onChange) {
  const query = window.matchMedia?.(reducedMotionQuery)
  query?.addEventListener?.('change', onChange)
  return () => query?.removeEventListener?.('change', onChange)
}

function prefersReducedMotion() {
  return window.matchMedia?.(reducedMotionQuery).matches ?? true
}

const heroTheme = {
  token: { fontFamily: 'inherit' },
  components: {
    Button: {
      controlHeight: 48,
      defaultBg: '#F1EFDF',
      defaultBorderColor: '#F1EFDF',
      defaultColor: '#07503F',
      defaultHoverBg: '#B8C9A9',
      defaultHoverBorderColor: '#B8C9A9',
      defaultHoverColor: '#07503F',
      defaultActiveBg: '#B8C9A9',
      defaultActiveBorderColor: '#B8C9A9',
      defaultActiveColor: '#07503F',
      defaultShadow: 'none',
      fontWeight: 600,
    },
  },
}

function HeroVideo() {
  const [ready, setReady] = useState(false)
  const videoRef = useRef(null)
  useEffect(() => {
    const video = videoRef.current
    if (!video || !window.IntersectionObserver) return

    const observer = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) video.pause()
      else if (video.paused && !video.error) video.play().catch(() => {})
    })
    observer.observe(video)
    return () => observer.disconnect()
  }, [])

  return <video
    ref={videoRef}
    className="home-hero-video"
    data-ready={ready}
    src={videoSource}
    poster={posterSource}
    autoPlay
    muted
    loop
    playsInline
    preload="metadata"
    aria-hidden="true"
    onPlaying={() => setReady(true)}
    onError={() => setReady(false)}
  />
}

export default function HeroSection() {
  const reduceMotion = useSyncExternalStore(subscribeToMotionPreference, prefersReducedMotion, () => true)
  return (
    <ConfigProvider theme={heroTheme} wave={{ disabled: true }}>
      <section className="home-hero" id="home" aria-labelledby="home-hero-title">
        <img className="home-hero-poster" src={posterSource} alt="" fetchPriority="high" width="1920" height="1080" />
        <Flex vertical justify="center" className="home-hero-copy">
          <Typography.Title id="home-hero-title" className="home-hero-title">
            <span className="home-hero-line">Hiểu đồng ruộng,</span>{' '}
            <em className="home-hero-line">chủ động canh tác.</em>
          </Typography.Title>
          <Typography.Paragraph className="home-hero-intro">
            Smart Farm kết nối cảm biến IoT và dữ liệu từ UAV để theo dõi điều kiện đồng ruộng và đưa ra quyết định canh tác.
          </Typography.Paragraph>
          <Flex className="home-hero-actions" gap={12} wrap>
            <ConsultationButton className="home-hero-cta" pill />
            <Button className="home-hero-cta home-hero-outline" shape="round" href="#how-it-works">Xem cách hoạt động</Button>
          </Flex>
        </Flex>
        <div className="home-hero-scrim" aria-hidden="true" />
        <a className="home-hero-scroll" href="#sensor-band">Cuộn để khám phá <Icon name="down" size={18} /></a>
        {!reduceMotion && <HeroVideo />}
      </section>
    </ConfigProvider>
  )
}
