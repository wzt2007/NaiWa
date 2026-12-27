# Private stdio worker. No sockets, HTTP clients, remote code or model downloads.
import sys, os, json, time, threading, ctypes
os.environ["TOKENIZERS_PARALLELISM"] = "false"
parent=int(sys.argv[1]); last=[time.monotonic()]
def watchdog():
    k=ctypes.windll.kernel32
    k.OpenProcess.restype=ctypes.c_void_p
    handle=k.OpenProcess(0x100000,False,parent)
    if not handle: os._exit(0)
    k.WaitForSingleObject.argtypes=[ctypes.c_void_p,ctypes.c_uint32]
    while True:
        if k.WaitForSingleObject(handle,1000)==0 or time.monotonic()-last[0]>180:os._exit(0)
threading.Thread(target=watchdog,daemon=True).start()
try:
    import numpy as np
    import onnxruntime as ort
    from tokenizers import Tokenizer
    ort.disable_telemetry_events()
    options=ort.SessionOptions(); options.intra_op_num_threads=min(4,max(1,(os.cpu_count() or 2)//2));options.inter_op_num_threads=1
    options.log_severity_level=3
    session=ort.InferenceSession(os.path.join(os.path.dirname(__file__),"model.onnx"),sess_options=options,providers=["CPUExecutionProvider"])
    tok=Tokenizer.from_file(os.path.join(os.path.dirname(__file__),"tokenizer.json"))
    tok.enable_truncation(max_length=512,stride=64)
    names={x.name for x in session.get_inputs()}
except Exception as e:
    sys.stdout.buffer.write((json.dumps({"error":"初始化失败："+type(e).__name__+"；请检查本地运行包及 Windows VC++ 运行库"},ensure_ascii=True)+"\n").encode("utf8"));sys.stdout.buffer.flush();sys.exit(1)
for raw in sys.stdin.buffer:
    last[0]=time.monotonic()
    try:
        request=json.loads(raw); texts=request["texts"]
        if not isinstance(texts,list) or len(texts)>8:raise ValueError("invalid batch")
        result=[]; passages=[]
        for text in texts:
            if not isinstance(text,str) or len(text)>200000:raise ValueError("text too long")
            encoded=tok.encode(text); chunks=[encoded]+encoded.overflowing
            vectors=[]; spans=[]
            for chunk in chunks:
                last[0]=time.monotonic()
                ids=np.asarray([chunk.ids],dtype=np.int64)
                feed={"input_ids":ids,"attention_mask":np.ones_like(ids)}
                if "token_type_ids" in names:feed["token_type_ids"]=np.zeros_like(ids)
                output=session.run(None,{k:v for k,v in feed.items() if k in names})[0]
                v=output[0,0,:] if output.ndim==3 else output[0]
                v=v.astype(np.float32); norm=np.linalg.norm(v)
                if len(v)!=1024 or not np.isfinite(v).all() or norm<=0:raise ValueError("invalid embedding")
                vectors.append((v/norm).tolist())
                positions=[(a,b) for a,b in chunk.offsets if b>a]
                spans.append(text[min(a for a,b in positions):max(b for a,b in positions)] if positions else text)
            result.append(vectors);passages.append(spans)
        response={"vectors":result,"passages":passages}
    except Exception as e:response={"error":type(e).__name__}
    sys.stdout.buffer.write((json.dumps(response,separators=(",",":"))+"\n").encode("utf8"));sys.stdout.buffer.flush();last[0]=time.monotonic()
