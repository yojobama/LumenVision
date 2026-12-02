// A model about to be uploaded: shared by the Models page and the Add Sink dialog.
export const MODEL_VARIANTS = ['YOLOv8', 'YOLOv11'];

export interface ModelDraft {
  name: string;
  variant: number;
  inputSize: number;
  confThreshold: number;
  nmsThreshold: number;
  modelFile: File | null;
  labelsFile: File | null;
}

export const emptyModelDraft = (): ModelDraft => ({
  name: '', variant: 0, inputSize: 640, confThreshold: 0.25, nmsThreshold: 0.45, modelFile: null, labelsFile: null,
});

export const modelDraftValid = (d: ModelDraft) => d.name.trim() !== '' && d.modelFile !== null;
