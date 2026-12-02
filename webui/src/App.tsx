import React, { useState, useEffect } from 'react';
import { Routes, Route, NavLink, useNavigate, useLocation } from 'react-router-dom';
import {
  Settings,
  Sun,
  Moon,
  RefreshCw,
  Target,
  BarChart3,
  Wifi,
  WifiOff,
  AlertTriangle,

  Workflow,
  Gauge,
  Layers,
  Film,
  Grid3x3,
  Camera,
  Box,
  ScrollText,
} from 'lucide-react';
import StereoPage from './components/StereoPage';
import { DashboardPage } from './pages/DashboardPage';
import { SettingsPage } from './pages/SettingsPage';
import { GraphPage } from './pages/GraphPage';
import { MatchPage } from './pages/MatchPage';
import { RecordingsPage } from './pages/RecordingsPage';
import { SnapshotsPage } from './pages/SnapshotsPage';
import { ModelsPage } from './pages/ModelsPage';
import { CalibrationPage } from './pages/CalibrationPage';
import { CalibrationWizardPage } from './pages/CalibrationWizardPage';
import { StereoCalibrationWizardPage } from './pages/StereoCalibrationWizardPage';

import { useAppData } from './hooks/useAppData';
import { useSnapshot } from './hooks/StateContext';
import { Button } from './components/ui';
import { LogPanel } from './components/LogPanel';
import type { LogPanelTab } from './components/LogPanel';
import { useToast } from './contexts/ToastContext';

const useDarkMode = () => {
  const [darkMode, setDarkMode] = useState(() => {
    const saved = localStorage.getItem('darkMode');
    return saved ? JSON.parse(saved) : true;
  });

  useEffect(() => {
    localStorage.setItem('darkMode', JSON.stringify(darkMode));
    if (darkMode) {
      document.documentElement.classList.add('dark');
    } else {
      document.documentElement.classList.remove('dark');
    }
  }, [darkMode]);

  return [darkMode, setDarkMode] as const;
}

const Header: React.FC<{
  connected: boolean;
  alertCount: number;
  darkMode: boolean;
  onToggleDarkMode: () => void;
  logsOpen: boolean;
  onToggleLogs: () => void;
  onShowAlerts: () => void;
}> = ({ connected, alertCount, darkMode, onToggleDarkMode, logsOpen, onToggleLogs, onShowAlerts }) => {
  // the one status indicator: connection first, then outstanding server alerts; clicking it opens the log panel on the right tab
  const status = !connected
    ? { label: 'Reconnecting', icon: WifiOff, style: 'bg-red-100 text-red-800 dark:bg-red-900 dark:text-red-200', onClick: onToggleLogs }
    : alertCount > 0
    ? { label: `${alertCount} alert${alertCount === 1 ? '' : 's'}`, icon: AlertTriangle, style: 'bg-amber-100 text-amber-800 dark:bg-amber-900 dark:text-amber-200', onClick: onShowAlerts }
    : { label: 'Connected', icon: Wifi, style: 'bg-green-100 text-green-800 dark:bg-green-900 dark:text-green-200', onClick: onToggleLogs };
  const StatusIcon = status.icon;
  return (
    <header className="shrink-0 bg-white dark:bg-gray-800 shadow-sm border-b border-gray-200 dark:border-gray-700">
      <div className="px-6 py-3 flex items-center justify-between">
        <div className="flex items-center gap-4">
          <div className="flex items-center gap-2">
            <Target className="w-7 h-7 text-blue-600" aria-hidden="true" />
            <span className="text-xl font-bold text-gray-900 dark:text-white">LumenVision</span>
          </div>
          <button onClick={status.onClick} className={`px-3 py-1 rounded-full text-sm font-medium flex items-center gap-1 ${status.style}`}
            title={alertCount > 0 && connected ? 'Show the alerts' : 'Show the logs'}>
            <StatusIcon className="w-4 h-4" aria-hidden="true" />{status.label}
          </button>
        </div>
        <div className="flex items-center gap-2">
          <Button onClick={onToggleLogs} aria-pressed={logsOpen} title="Logs and alerts (`)" className="gap-2">
            <ScrollText className="w-4 h-4" aria-hidden="true" />Logs
          </Button>
          <Button onClick={onToggleDarkMode} aria-label={darkMode ? 'Switch to the light theme' : 'Switch to the dark theme'} title="Toggle the theme">
            {darkMode ? <Sun className="w-4 h-4" aria-hidden="true" /> : <Moon className="w-4 h-4" aria-hidden="true" />}
          </Button>
        </div>
      </div>
    </header>
  );
};

const NAV_ITEMS = [
  { to: '/', label: 'Dashboard', icon: BarChart3, end: true },
  { to: '/graph', label: 'Graph', icon: Workflow, end: false },
  { to: '/calibration', label: 'Calibration', icon: Grid3x3, end: false },
  { to: '/stereo', label: 'Stereo', icon: Layers, end: false },
  { to: '/match', label: 'Match', icon: Gauge, end: false },
  { to: '/recordings', label: 'Recordings', icon: Film, end: false },
  { to: '/snapshots', label: 'Snapshots', icon: Camera, end: false },
  { to: '/models', label: 'Models', icon: Box, end: false },
  { to: '/settings', label: 'Settings', icon: Settings, end: false },
];

const Navigation: React.FC<{ streamingCount: number }> = ({ streamingCount }) => (
  <nav aria-label="Main" className="shrink-0 bg-white dark:bg-gray-800 border-b border-gray-200 dark:border-gray-700">
    <div className="px-6">
      <div className="flex space-x-8">
        {NAV_ITEMS.map(item => (
          <NavLink
            key={item.to}
            to={item.to}
            end={item.end}
            className={({ isActive }) => `flex items-center space-x-2 py-4 px-2 border-b-2 font-medium text-sm transition-colors ${isActive ? 'border-blue-500 text-blue-600 dark:text-blue-400' : 'border-transparent text-gray-500 hover:text-gray-700 dark:text-gray-400 dark:hover:text-gray-300'}`}
          >
            <item.icon className="w-4 h-4" />
            <span>{item.label}</span>
            {item.to === '/' && streamingCount > 0 && (
              <span className="bg-red-500 text-white text-xs rounded-full px-2 py-0.5 min-w-[20px] h-5 flex items-center justify-center">{streamingCount}</span>
            )}
          </NavLink>
        ))}
      </div>
    </div>
  </nav>
);

function App() {
  const navigate = useNavigate();
  const isGraph = useLocation().pathname.startsWith('/graph');
  const [darkMode, setDarkMode] = useDarkMode();
  const { connected } = useSnapshot();
  const [logsOpen, setLogsOpen] = useState(false);
  const [logsTab, setLogsTab] = useState<LogPanelTab>('logs');
  // the backtick key opens and closes the log drawer, except while typing in a field
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (e.key !== '`' || e.ctrlKey || e.metaKey || e.altKey) return;
      if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)) return;
      e.preventDefault();
      setLogsOpen(open => !open);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);
  const {
    sources,
    sinks,
    streamingSinks,
    loading,
    alerts,
    systemStats,
    deviceStats,
    loadData,
    stopStream,
    handleStreamError,
    handleToggleSink,
    handleTogglePreview,
    setStreamingSinks
  } = useAppData();
  const showToast = useToast();

  const toggleDarkMode = () => {
    setDarkMode(!darkMode);
  };

  if (loading) {
    return (
      <div className="min-h-screen bg-gray-50 dark:bg-gray-900 flex items-center justify-center">
        <div className="text-center">
          <div className="animate-spin rounded-full h-32 w-32 border-b-2 border-blue-600 mx-auto mb-4">
            <RefreshCw className="w-32 h-32 text-blue-600" />
          </div>
          <p className="text-gray-600 dark:text-gray-400 text-lg">Loading LumenVision...</p>
          <p className="text-gray-500 dark:text-gray-500 text-sm mt-2">Connecting to {window.location.origin}</p>
        </div>
      </div>
    );
  }

  return (
    <div className={`h-screen transition-colors duration-200 ${darkMode ? 'dark' : ''}`}>
      <div className="h-screen flex flex-col bg-gray-50 dark:bg-gray-900">
        <Header
          connected={connected}
          alertCount={alerts.length}
          darkMode={darkMode}
          onToggleDarkMode={toggleDarkMode}
          logsOpen={logsOpen}
          onToggleLogs={() => setLogsOpen(open => !open)}
          onShowAlerts={() => { setLogsTab('alerts'); setLogsOpen(true); }}
        />
        <Navigation streamingCount={streamingSinks.size} />

        <main className={`flex-1 min-h-0 ${isGraph ? 'overflow-hidden' : 'overflow-auto p-6'}`}>
          <Routes>
            <Route path="/" element={
              <DashboardPage
                systemStats={systemStats}
                deviceStats={deviceStats}
                streamingSinks={streamingSinks}
                sources={sources}
                sinks={sinks}
                onStopAllStreams={()=>setStreamingSinks(new Set())}
                onStopStream={stopStream}
                onStreamError={handleStreamError}
                onTogglePreview={handleTogglePreview}
                onGoToSinks={()=>navigate('/graph')}
                onGoToSources={()=>navigate('/graph')}
                onToggleSink={handleToggleSink}
              />
            } />
            <Route path="/graph" element={<GraphPage onToast={showToast} darkMode={darkMode} />} />
            <Route path="/stereo" element={
              <StereoPage sources={sources} sinks={sinks} onToast={showToast} onRefresh={loadData} />
            } />
            <Route path="/match" element={<MatchPage />} />
            <Route path="/recordings" element={<RecordingsPage onToast={showToast} />} />
            <Route path="/snapshots" element={<SnapshotsPage onToast={showToast} />} />
            <Route path="/models" element={<ModelsPage onToast={showToast} />} />
            <Route path="/settings" element={<SettingsPage onToast={showToast} />} />
            <Route path="/calibration" element={<CalibrationPage sources={sources} onToast={showToast} />} />
            <Route path="/calibration/stereo/:sessionId" element={<StereoCalibrationWizardPage onToast={showToast} />} />
            <Route path="/calibration/camera/:sessionId" element={<CalibrationWizardPage onToast={showToast} />} />
          </Routes>
        </main>

        {logsOpen && <LogPanel tab={logsTab} onTabChange={setLogsTab} onClose={() => setLogsOpen(false)} />}
      </div>
    </div>
  );
}

export default App;
