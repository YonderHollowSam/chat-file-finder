# SPDX-License-Identifier: MPL-2.0
"""Isolated Windows test only. Requires the inspected Codex_Stock_Model_Watch fixture."""
import hashlib, importlib.util, json, os, queue, subprocess, sys, tempfile, threading, time
from pathlib import Path
script,exe,wire=Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve(),sys.argv[3]
unplug='--unplug' in sys.argv
noid='--no-id' in sys.argv
if wire not in ('ws','sse'): raise ValueError('transport')
if hashlib.sha256(script.read_bytes()).hexdigest()!='31d47c2f87b5ba457c1a5ab47e7b69944db0e72533d609465bdfec98386d376a':raise ValueError('fixture')
base=Path(__file__).resolve().parents[1]
known=json.loads((base/'compatibility.json').read_text(encoding='utf-8'))
version=exe.parents[2].name.split('_')[1]
if known.get(version)!=hashlib.sha256(exe.read_bytes()).hexdigest().upper():raise ValueError('binary')
spec=importlib.util.spec_from_file_location('fixture',script)
sc=importlib.util.module_from_spec(spec);spec.loader.exec_module(sc)
from xml.etree import ElementTree
release=ElementTree.parse(base/'Directory.Build.props').findtext('.//Version')
app=base/'artifacts'/'release'/release/'win-x64'/'ChatFileFinder.exe'
probe=base/'tests/bin/Release/net10.0-windows/win-x64/Tests.exe'
stream=sc.stream
expected={};barrier=threading.Barrier(2,timeout=15)
def parallel(case,request):
    if request.get('generate') is False:
        yield from stream(case,request);return
    index=barrier.wait()
    for event in stream(case,request):
        if event['type'] in ('response.created','response.completed'):
            response=event['response']
            response['model']='qa-server-'+str(index)
            expected[response['id']]=response['model']
            if event['type']=='response.completed':
                if index==0:
                    if noid:
                        yield {'type':'codex.response.metadata','headers':{'openai-model':sc.WANTED}}
                    yield {'type':'codex.response.metadata','response_id':response['id'],
                           'headers':{'OpenAI-Model':[response['model']]}}
                else:
                    yield {'type':'response.in_progress','response':{'id':response['id'],
                           'headers':{'x-openai-model':response['model']}}}
        yield event
sc.stream=parallel
with tempfile.TemporaryDirectory(prefix='stock-parallel-') as folder,sc.fixture('body_only',wire) as (url,counts):
    env,work,home=sc.isolated(Path(folder).resolve(),url,wire)
    # Use the selected SDK's host for the isolated test runner only.
    if os.environ.get("DOTNET_ROOT_X64"):
        env["DOTNET_ROOT_X64"]=os.environ["DOTNET_ROOT_X64"]
    env.pop('RUST_LOG',None);env.pop('LOG_FORMAT',None)
    env['MODELWATCH_STOCK_ROOT']=str(exe.parents[2])
    env['STOCK_QA']='isolated'
    env['CHECK_MODEL_HEADERS']='yes'
    if noid:env['CHECK_HEADER_GRID']='yes'
    env.pop('CODEX_CLI_PATH',None)
    projects=[work/'QA-project-A',work/'QA-project-B']
    for p in projects:p.mkdir()
    gui=subprocess.Popen([str(app),'--watch-only'],env=env,cwd=work)
    def ui(*args):
        return subprocess.run([str(probe),'--stock-ui',str(gui.pid),*args],cwd=work,env=env,timeout=105).returncode
    proc=None
    try:
        assert ui('ready')==0
        env['MODELWATCH_INTEGRATED']='1'
        env['CODEX_CLI_PATH']=str(app)
        proc=subprocess.Popen([env['CODEX_CLI_PATH'],'-c','features.prefer_mxc=true','app-server','--analytics-default-enabled'],
            env=env,cwd=work,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        inbox=queue.Queue()
        def receive():
            for raw in proc.stdout:
                data=json.loads(raw)
                if data.get('method')=='turn/completed' or 'id' in data:inbox.put(data)
        threading.Thread(target=receive,daemon=True).start()
        def send(method,i=None,**params):
            request={'method':method,'params':params}
            if i:request['id']=i
            proc.stdin.write(json.dumps(request).encode()+b'\n');proc.stdin.flush()
        def result(i):
            while True:
                msg=inbox.get(timeout=25)
                if msg.get('id')==i:
                    assert not msg.get('error'), 'protocol error'
                    return msg['result']
        send('initialize',1,clientInfo={'name':'watch_offline_check','version':'1.0'},capabilities={'experimentalApi':True})
        result(1);send('initialized')
        ids=[]
        for n,project in enumerate(projects):
            send('thread/start',n+2,modelProvider='watch_test',model=sc.WANTED,cwd=str(project),approvalPolicy='never',sandbox='read-only')
            ids.append(result(n+2)['thread']['id'])
        if unplug:
            assert ui('close')==0
            assert gui.wait(10)==0
        for n,tid in enumerate(ids):send('turn/start',n+5,threadId=tid,input=[{'type':'text','text':'Reply OK only.'}])
        done=set()
        while len(done)<2:
            msg=inbox.get(timeout=25)
            if msg.get('method')=='turn/completed':
                assert msg['params']['turn']['status']=='completed'
                done.add(msg['params']['threadId'])
        assert set(ids)==done and len(expected)==2 and len(set(expected.values()))==2
        print('PASS synthetic simultaneous responses via pinned stock binary',wire,flush=True)
        time.sleep(1)
        view=[]
        for tid,p in zip(ids,projects):
            usage=sc.read_usage(home,tid)
            assert len(usage)==1 and not usage.intersection(counts['warmups'])
            view.extend([p.name,tid[-8:],expected[next(iter(usage))]])
        rc=0 if unplug else ui(*view)
        time.sleep(11)
        audit=sc.audit(home,ids[0])
        print('marker audit',audit,'GUI result',('viewer closed' if unplug else rc),'warmups',len(counts['warmups']),flush=True)
        assert rc==0 and audit=='clean*'
    finally:
        if proc:
            proc.stdin.close()
            try:proc.wait(10)
            except subprocess.TimeoutExpired:proc.terminate();proc.wait(4)
            print('relay exit',proc.returncode,'stderr empty',not bool(proc.stderr.read()))
        if gui.poll() is None:
            try:
                ui('close')
                gui.wait(5)
            finally:
                if gui.poll() is None:
                    gui.terminate()
                    gui.wait(5)
