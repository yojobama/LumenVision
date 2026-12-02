import React from 'react';
import { Cpu, HardDrive, MemoryStick, Thermometer, Layers } from 'lucide-react';
import { useSnapshot } from '../hooks/StateContext';
import { AcceleratorCards } from './AcceleratorCards';

const Stat: React.FC<{ icon: React.ElementType; color: string; label: string; value: string }> = ({ icon: Icon, color, label, value }) => (
  <div className="bg-white dark:bg-gray-800 rounded-lg shadow p-4 flex items-center gap-3">
    <Icon className={`w-6 h-6 ${color}`} aria-hidden="true" />
    <div>
      <div className="text-xs text-gray-500 dark:text-gray-400">{label}</div>
      <div className="text-lg font-bold text-gray-900 dark:text-white">{value}</div>
    </div>
  </div>
);

// The one system-stats view: the device's CPU, memory, disk and temperature, plus the accelerators.
export const SystemStatsCards: React.FC = () => {
  const { snapshot } = useSnapshot();
  if (!snapshot) return null;
  const d = snapshot.Device;
  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 lg:grid-cols-5 gap-4">
        <Stat icon={Cpu} color="text-purple-600" label="CPU" value={`${d.CpuUsagePercent}%`} />
        <Stat icon={MemoryStick} color="text-orange-600" label="RAM" value={`${d.RamUsageMb} MB`} />
        <Stat icon={HardDrive} color="text-red-600" label="Disk" value={`${d.DiskUsagePercent}%`} />
        <Stat icon={Thermometer} color="text-blue-600" label="Temperature" value={d.TemperatureC > 0 ? `${d.TemperatureC}°C` : '—'} />
        <Stat icon={Layers} color="text-green-600" label="Sources / sinks" value={`${snapshot.Sources.length} / ${snapshot.Sinks.length}`} />
      </div>
      <AcceleratorCards accelerators={d.Accelerators ?? []} compact />
    </div>
  );
};
