import { PipelineNode } from './PipelineNode';
import { BoundEdge } from './BoundEdge';

// React Flow's node and edge type tables; a stable module-level object so the graph does not remount its nodes.
export const nodeTypes = { pipelineNode: PipelineNode };
export const edgeTypes = { bound: BoundEdge };
