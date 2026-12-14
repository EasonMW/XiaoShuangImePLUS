class PcmWorklet extends AudioWorkletProcessor {
  constructor() {
    super();
    this.take = '';
    this.port.onmessage = ({data}) => {
      this.take = data.take;
      this.n = 0; this.sum = 0; this.phase = 0;
      this.block = new ArrayBuffer(1280);
      this.out = new DataView(this.block);
      this.offset = 0;
    };
  }
  process(inputs) {
    const samples = inputs[0]?.[0];
    if (!this.take || !samples) return true;
    for (const v of samples) {
      this.sum += v; ++this.n; this.phase += 16000;
      if (this.phase < sampleRate) continue;
      const sample = Math.max(-1, Math.min(1, this.sum / this.n));
      this.out.setInt16(this.offset, Math.round(sample * (sample < 0 ? 32768 : 32767)), true);
      this.phase -= sampleRate; this.sum = 0; this.n = 0; this.offset += 2;
      if (this.offset === this.block.byteLength) {
        this.port.postMessage({take:this.take, bytes:this.block}, [this.block]);
        this.block = new ArrayBuffer(3200);
        this.out = new DataView(this.block);
        this.offset = 0;
      }
    }
    return true; // Output stays silent; no microphone monitoring through speakers.
  }
}
registerProcessor('pcm-sender', PcmWorklet);
