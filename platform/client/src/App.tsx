import { BrowserRouter, NavLink, Route, Routes } from 'react-router-dom'
import { useLiveState } from './live'
import { Compare } from './pages/Compare'
import { Dashboard } from './pages/Dashboard'
import { Environments } from './pages/Environments'
import { RunDetail } from './pages/RunDetail'
import { Runs } from './pages/Runs'
import { TestData } from './pages/TestData'
import { Tests } from './pages/Tests'
import { TestHistory } from './pages/TestHistory'

function LiveIndicator() {
  const state = useLiveState()
  const label = { connecting: 'Connecting…', live: 'Live', reconnecting: 'Reconnecting…', offline: 'Offline: retrying' }[state]
  return (
    <span className={`live live-${state}`} role="status" title="Real-time connection to the platform (SignalR)">
      <span className="live-dot" aria-hidden="true" /> {label}
    </span>
  )
}

export default function App() {
  return (
    <BrowserRouter>
      <div className="app viz-root">
        <nav className="nav">
          <span className="brand">OffenderWatch <span className="muted">Test Management</span></span>
          <NavLink to="/" end>Dashboard</NavLink>
          <NavLink to="/runs">Runs</NavLink>
          <NavLink to="/compare">Compare</NavLink>
          <NavLink to="/tests">Tests</NavLink>
          <NavLink to="/test-data">Test data</NavLink>
          <NavLink to="/environments">Environments</NavLink>
          <LiveIndicator />
        </nav>
        <main>
          <Routes>
            <Route path="/" element={<Dashboard />} />
            <Route path="/runs" element={<Runs />} />
            <Route path="/runs/:id" element={<RunDetail />} />
            <Route path="/compare" element={<Compare />} />
            <Route path="/tests" element={<Tests />} />
            <Route path="/tests/:id" element={<TestHistory />} />
            <Route path="/test-data" element={<TestData />} />
            <Route path="/environments" element={<Environments />} />
            <Route path="*" element={<p className="page">Page not found.</p>} />
          </Routes>
        </main>
      </div>
    </BrowserRouter>
  )
}
