"""Manual training controls. Viewing status never starts inference, training or a paid API call."""
import argparse
from datetime import datetime
import json
from pathlib import Path
import subprocess
import sys
import time

ROOT=Path(__file__).resolve().parents[1]
STATE=ROOT/'.debug/training_v2/status.json'
PYTHON=ROOT/'yolo/uno-recognition-2026-11-20/.venv/Scripts/python.exe'
MODELS=ROOT/'yolo/uno-recognition-2026-11-20/models'

def read_state():
    try:return json.loads(STATE.read_text(encoding='utf-8'))
    except (OSError,ValueError):return {}

def show(state):
    names={'starting':'正在启动','training':'正在训练','complete':'训练已完成','failed':'训练失败'}
    print('\n状态：'+names.get(state.get('state'),'尚无训练记录'))
    if 'epoch' in state:print(f"已完成：{state['epoch']}/{state.get('epochs','?')} 轮")
    metrics=state.get('metrics',{})
    for key,label in [('metrics/precision(B)','角标精确率'),('metrics/recall(B)','角标召回率'),('metrics/mAP50(B)','角标 mAP50')]:
        if key in metrics:print(f'{label}：{metrics[key]:.2%}')
    if state.get('run_dir'):
        run=Path(state['run_dir']);print('逐轮结果：',run/'results.csv');print('最佳检查点：',run/'weights/best.pt')
    if state.get('candidate'):print('完成后的模型：',state['candidate'])
    if state.get('message'):print('错误：',state['message'])
    print('以上是验证集指标；新旧模型比较请运行 evaluate_training.bat。',flush=True)

def stream(command,log):
    log.parent.mkdir(parents=True,exist_ok=True)
    with log.open('w',encoding='utf-8') as output:
        process=subprocess.Popen(command,cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,
            text=True,encoding='utf-8',errors='replace',bufsize=1)
        try:
            for line in process.stdout:
                print(line,end='',flush=True);output.write(line);output.flush()
            return process.wait()
        except KeyboardInterrupt:
            print('\n已请求停止。请等进程退出后再开始新的训练。',flush=True)
            process.wait();return 130

def main():
    try:sys.stdout.reconfigure(encoding='utf-8',errors='replace')
    except AttributeError:pass
    parser=argparse.ArgumentParser();parser.add_argument('action',choices=['status','watch','train','evaluate']);parser.add_argument('--epochs',type=int,default=12);parser.add_argument('--dry-run',action='store_true');args=parser.parse_args()
    state=read_state()
    if args.action in ('status','watch'):
        last=None
        while True:
            state=read_state();text=json.dumps(state,sort_keys=True)
            if text!=last:show(state);last=text
            if args.action=='status' or state.get('state') not in ('starting','training'):return 0
            time.sleep(5)
    if state.get('state') in ('starting','training') and not args.dry_run:
        print('当前训练仍在进行。请等本轮结束，再开始新训练或模型比较。');return 2
    if args.action=='train':
        if args.epochs<1 or args.epochs>200:raise ValueError('训练轮数应在 1 到 200 之间')
        data=ROOT/'data/uno_hand_lowlight_v2/data.yaml'
        if not data.exists():print('数据集尚未准备好：',data);return 2
        stamp=datetime.now().strftime('%Y%m%d_%H%M%S');name='uno_hand_lowlight_'+stamp
        candidate=MODELS/('best_hand_lowlight_'+stamp+'.pt')
        command=[str(PYTHON),'-u',str(ROOT/'tools/train_uno_hand.py'),'--epochs',str(args.epochs),'--batch','12',
            '--data',str(data),'--initial',str(MODELS/'best_hand_candidate_20261121.pt'),'--name',name,
            '--candidate',str(candidate),'--status',str(STATE),'--lr','0.0001']
        log=ROOT/'.debug/training_v2'/('train_'+stamp+'.log')
        print('开始一轮独立训练；本轮及旧模型都不会覆盖。')
        print('数据：',data);print('计划轮数：',args.epochs);print('模型保存到：',candidate)
        print('请保留此窗口。Ctrl+C 可停止。相同数据反复训练不保证提升。',flush=True)
    else:
        candidate=Path(state.get('candidate',str(MODELS/'best_hand_lowlight_20261202.pt')))
        if not candidate.is_file():print('尚无已完成的新模型：',candidate);return 2
        folder=ROOT/'output'/('comparison_'+candidate.stem)
        command=[str(PYTHON),'-u',str(ROOT/'tools/evaluate_uno_lowlight.py'),'--candidate',str(candidate),'--output',str(folder)]
        log=folder/'evaluation.log'
        print('只比较模型，不启动训练、不调用大模型 API、不切换服务默认权重。')
        print('对比报告：',folder/'comparison.json',flush=True)
    if args.dry_run:
        print(subprocess.list2cmdline(command));return 0
    # Prevent two manual launcher windows racing before the child writes its first status.
    lock=None
    if args.action=='train':
        import msvcrt
        STATE.parent.mkdir(parents=True,exist_ok=True);lock=(STATE.parent/'manual_train.lock').open('a+b');lock.seek(0)
        try:msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        except OSError:
            lock.close();print('另一个训练启动窗口已经在运行。');return 2
    result=stream(command,log)
    if lock is not None:lock.close()
    print('\n日志：',log)
    if args.action=='train':show(read_state())
    elif result==0:
        report=json.loads((folder/'comparison.json').read_text(encoding='utf-8'));lines=[]
        for condition,label in [('normal','正常光'),('lowlight','暗光'),('fan','合成重叠手牌'),('extra_real','新增真实角标')]:
            a=report['models']['current']['conditions'].get(condition);b=report['models']['candidate']['conditions'].get(condition)
            if a and b:lines.append(f"{label}角标 mAP50：旧 {a['map50']:.2%} → 新 {b['map50']:.2%}")
        lines.append('预设试用条件：'+('通过' if report['passes_preset_trial_gate'] else '未通过，保留原模型'))
        lines.append('合成和暗光变体指标不等于 Quest 真机准确率；模型未自动切换。')
        summary='\n'.join(lines);print(summary);(folder/'结果摘要.txt').write_text(summary,encoding='utf-8-sig')
    return result

if __name__=='__main__':raise SystemExit(main())
