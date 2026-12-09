using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ShuangpinIme.Core.Ai;

/// <summary>
/// AOT-safe dynamic P/Invoke binding for llama.cpp (b13098 ABI).
/// Loads llama.dll on demand from the ai/ directory so startup stays zero-overhead when AI is not installed.
/// </summary>
internal sealed unsafe class LlamaCppNative : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct LlamaBatch
    {
        public int n_tokens;
        public int* token;
        public float* embd;
        public int* pos;
        public int* n_seq_id;
        public int** seq_id;
        public sbyte* logits;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LlamaModelParams
    {
        public nint devices;
        public nint tensor_buft_overrides;
        public int n_gpu_layers;
        public int split_mode;
        public int load_mode;
        public int lazy_mode;
        public int main_gpu;
        public nint tensor_split;
        public nint progress_callback;
        public nint progress_callback_user_data;
        public nint kv_overrides;
        public byte vocab_only;
        public byte check_tensors;
        public byte use_extra_bufts;
        public byte no_host;
        public byte no_alloc;
        public byte load_mtp;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LlamaContextParams
    {
        public uint n_ctx;
        public uint n_batch;
        public uint n_ubatch;
        public uint n_seq_max;
        public uint n_rs_seq;
        public uint n_outputs_max;
        public uint n_outputs_max_per_seq;
        public int n_threads;
        public int n_threads_batch;

        public int ctx_type;
        public int rope_scaling_type;
        public int pooling_type;
        public int attention_type;
        public int flash_attn_type;

        public float rope_freq_base;
        public float rope_freq_scale;
        public float yarn_ext_factor;
        public float yarn_attn_factor;
        public float yarn_beta_fast;
        public float yarn_beta_slow;
        public uint yarn_orig_ctx;

        public nint cb_eval;
        public nint cb_eval_user_data;

        public int type_k;
        public int type_v;

        public nuint moe_cache_size;
        public float moe_cache_cpu_share;

        public nint abort_callback;
        public nint abort_callback_data;

        public byte embeddings;
        public byte offload_kqv;
        public byte no_perf;
        public byte op_offload;
        public byte swa_full;
        public byte kv_unified;

        public nint samplers;
        public nuint n_samplers;
        public nint ctx_other;
    }

    private nint _libHandle;
    private readonly List<nint> _depHandles = [];
    private bool _backendInitialized;

    public delegate* unmanaged[Cdecl]<void> BackendInit;
    public delegate* unmanaged[Cdecl]<void> BackendFree;
    public delegate* unmanaged[Cdecl]<LlamaModelParams> ModelDefaultParams;
    public delegate* unmanaged[Cdecl]<LlamaContextParams> ContextDefaultParams;
    public delegate* unmanaged[Cdecl]<byte*, LlamaModelParams, nint> ModelLoadFromFile;
    public delegate* unmanaged[Cdecl]<nint, void> ModelFree;
    public delegate* unmanaged[Cdecl]<nint, LlamaContextParams, nint> InitFromModel;
    public delegate* unmanaged[Cdecl]<nint, void> Free;
    public delegate* unmanaged[Cdecl]<nint, nint> ModelGetVocab;
    public delegate* unmanaged[Cdecl]<nint, int> VocabNTokens;
    public delegate* unmanaged[Cdecl]<nint, int, byte> VocabIsEog;
    public delegate* unmanaged[Cdecl]<nint, int> VocabBos;
    public delegate* unmanaged[Cdecl]<nint, byte*, int, int*, int, byte, byte, int> Tokenize;
    public delegate* unmanaged[Cdecl]<nint, int, byte*, int, int, byte, int> TokenToPiece;
    public delegate* unmanaged[Cdecl]<int, int, int, LlamaBatch> BatchInit;
    public delegate* unmanaged[Cdecl]<LlamaBatch, void> BatchFree;
    public delegate* unmanaged[Cdecl]<nint, LlamaBatch, int> Decode;
    public delegate* unmanaged[Cdecl]<nint, int, float*> GetLogitsIth;
    public delegate* unmanaged[Cdecl]<nint, nint> GetMemory;
    public delegate* unmanaged[Cdecl]<nint, byte, void> MemoryClear;
    public delegate* unmanaged[Cdecl]<nint, int, int, int, byte> MemorySeqRm;
    public delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<int, byte*, nint, void>, nint, void> LogSet;

    public bool IsLoaded => _libHandle != 0;
    public string? LastError { get; private set; }

    public bool TryLoad(string aiDir)
    {
        if (_libHandle != 0) return true;

        string llamaPath = Path.Combine(aiDir, "llama.dll");
        if (!File.Exists(llamaPath))
        {
            LastError = "未找到 llama.dll 运行库";
            return false;
        }

        // Preload core runtime dependencies in exact dependency order (leave ggml-cpu-*.dll for ggml_backend_load_all_from_path)
        nint ggmlHandle = 0;
        string[] coreDeps = ["libomp.dll", "ggml-base.dll", "ggml.dll"];
        foreach (string depName in coreDeps)
        {
            string depPath = Path.Combine(aiDir, depName);
            if (!File.Exists(depPath)) continue;
            if (NativeLibrary.TryLoad(depPath, out nint depHandle))
            {
                _depHandles.Add(depHandle);
                if (depName.Equals("ggml.dll", StringComparison.OrdinalIgnoreCase))
                    ggmlHandle = depHandle;
            }
        }

        // Register dynamic ggml CPU backends from ai/ directory
        if (ggmlHandle != 0 && NativeLibrary.TryGetExport(ggmlHandle, "ggml_backend_load_all_from_path", out nint pLoadBackends))
        {
            var loadBackends = (delegate* unmanaged[Cdecl]<byte*, void>)pLoadBackends;
            byte[] dirUtf8 = Encoding.UTF8.GetBytes(aiDir + '\0');
            fixed (byte* pDir = dirUtf8)
                loadBackends(pDir);
        }

        if (!NativeLibrary.TryLoad(llamaPath, out _libHandle))
        {
            LastError = !File.Exists(Path.Combine(aiDir, "libomp.dll"))
                ? "缺少 libomp.dll，请点击下方“重新检查 / 补齐 AI 组件”自动补齐"
                : "加载 llama.dll 失败（请确认已安装 VC++ 运行库并补齐 AI 组件）";
            return false;
        }

        if (!ResolveSymbols())
        {
            UnloadLibrary();
            return false;
        }

        if (LogSet != null)
            LogSet(&SilentLogCallback, 0);

        BackendInit();
        _backendInitialized = true;
        LastError = null;
        return true;
    }

    private bool ResolveSymbols()
    {
        if (!TryAddr("llama_backend_init", out nint pBackendInit) ||
            !TryAddr("llama_backend_free", out nint pBackendFree) ||
            !TryAddr("llama_model_default_params", out nint pModelDef) ||
            !TryAddr("llama_context_default_params", out nint pCtxDef) ||
            !TryAddr("llama_model_load_from_file", out nint pModelLoad) ||
            !TryAddr("llama_model_free", out nint pModelFree) ||
            !TryAddr("llama_init_from_model", out nint pInitFromModel) ||
            !TryAddr("llama_free", out nint pFree) ||
            !TryAddr("llama_model_get_vocab", out nint pGetVocab) ||
            !TryAddr("llama_vocab_n_tokens", out nint pVocabN) ||
            !TryAddr("llama_vocab_is_eog", out nint pVocabEog) ||
            !TryAddr("llama_vocab_bos", out nint pVocabBos) ||
            !TryAddr("llama_tokenize", out nint pTokenize) ||
            !TryAddr("llama_token_to_piece", out nint pTokenToPiece) ||
            !TryAddr("llama_batch_init", out nint pBatchInit) ||
            !TryAddr("llama_batch_free", out nint pBatchFree) ||
            !TryAddr("llama_decode", out nint pDecode) ||
            !TryAddr("llama_get_logits_ith", out nint pLogitsIth) ||
            !TryAddr("llama_get_memory", out nint pGetMem) ||
            !TryAddr("llama_memory_clear", out nint pMemClear) ||
            !TryAddr("llama_memory_seq_rm", out nint pMemSeqRm))
        {
            LastError = "llama.dll 导出符号不兼容，请通过设置中心重新下载推荐版本运行库";
            return false;
        }

        BackendInit = (delegate* unmanaged[Cdecl]<void>)pBackendInit;
        BackendFree = (delegate* unmanaged[Cdecl]<void>)pBackendFree;
        ModelDefaultParams = (delegate* unmanaged[Cdecl]<LlamaModelParams>)pModelDef;
        ContextDefaultParams = (delegate* unmanaged[Cdecl]<LlamaContextParams>)pCtxDef;
        ModelLoadFromFile = (delegate* unmanaged[Cdecl]<byte*, LlamaModelParams, nint>)pModelLoad;
        ModelFree = (delegate* unmanaged[Cdecl]<nint, void>)pModelFree;
        InitFromModel = (delegate* unmanaged[Cdecl]<nint, LlamaContextParams, nint>)pInitFromModel;
        Free = (delegate* unmanaged[Cdecl]<nint, void>)pFree;
        ModelGetVocab = (delegate* unmanaged[Cdecl]<nint, nint>)pGetVocab;
        VocabNTokens = (delegate* unmanaged[Cdecl]<nint, int>)pVocabN;
        VocabIsEog = (delegate* unmanaged[Cdecl]<nint, int, byte>)pVocabEog;
        VocabBos = (delegate* unmanaged[Cdecl]<nint, int>)pVocabBos;
        Tokenize = (delegate* unmanaged[Cdecl]<nint, byte*, int, int*, int, byte, byte, int>)pTokenize;
        TokenToPiece = (delegate* unmanaged[Cdecl]<nint, int, byte*, int, int, byte, int>)pTokenToPiece;
        BatchInit = (delegate* unmanaged[Cdecl]<int, int, int, LlamaBatch>)pBatchInit;
        BatchFree = (delegate* unmanaged[Cdecl]<LlamaBatch, void>)pBatchFree;
        Decode = (delegate* unmanaged[Cdecl]<nint, LlamaBatch, int>)pDecode;
        GetLogitsIth = (delegate* unmanaged[Cdecl]<nint, int, float*>)pLogitsIth;
        GetMemory = (delegate* unmanaged[Cdecl]<nint, nint>)pGetMem;
        MemoryClear = (delegate* unmanaged[Cdecl]<nint, byte, void>)pMemClear;
        MemorySeqRm = (delegate* unmanaged[Cdecl]<nint, int, int, int, byte>)pMemSeqRm;

        if (TryAddr("llama_log_set", out nint pLogSet))
            LogSet = (delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<int, byte*, nint, void>, nint, void>)pLogSet;

        return true;
    }

    private bool TryAddr(string name, out nint addr) =>
        NativeLibrary.TryGetExport(_libHandle, name, out addr);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SilentLogCallback(int level, byte* text, nint userData)
    {
        // Suppress verbose llama.cpp stderr spam inside desktop IME process
    }

    private void UnloadLibrary()
    {
        if (_backendInitialized && BackendFree != null)
        {
            try { BackendFree(); } catch { }
            _backendInitialized = false;
        }

        if (_libHandle != 0)
        {
            try { NativeLibrary.Free(_libHandle); } catch { }
            _libHandle = 0;
        }

        for (int i = _depHandles.Count - 1; i >= 0; i--)
        {
            try { NativeLibrary.Free(_depHandles[i]); } catch { }
        }
        _depHandles.Clear();
    }

    public void Dispose() => UnloadLibrary();
}
