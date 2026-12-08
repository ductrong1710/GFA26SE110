import { forwardRef } from 'react'
import '../../../styles/app-ui.css'

const PageTitle = forwardRef(function PageTitle({ className = '', ...props }, ref) {
  const classes = ['app-ui-page-title', className].filter(Boolean).join(' ')
  return <h1 {...props} ref={ref} className={classes} />
})

export default PageTitle
