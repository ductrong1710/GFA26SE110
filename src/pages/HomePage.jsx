import PublicInformation from '../components/PublicInformation'
import FeatureSection from '../components/FeatureSection'
import HeroSection from '../components/HeroSection'
import ResourceSection from '../components/ResourceSection'
import SensorBand from '../components/SensorBand'
import SiteFooter from '../components/SiteFooter'
import SiteHeader from '../components/SiteHeader'
import WorkflowSection from '../components/WorkflowSection'
import '../styles/homepage-hero.css'

export default function HomePage() {
  return (
    <>
      <SiteHeader homepage />
      <main>
        <HeroSection />
        <SensorBand />
        <FeatureSection />
        <PublicInformation />
        <WorkflowSection />
        <ResourceSection />
      </main>
      <SiteFooter />
    </>
  )
}
