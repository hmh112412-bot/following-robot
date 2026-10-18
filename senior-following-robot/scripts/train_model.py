"""Fine-tune an actual image detector on Unity-rendered elder images."""
from pathlib import Path
import argparse
import os
import shutil
import json

ROOT = Path(__file__).resolve().parents[1]
os.environ.setdefault("YOLO_CONFIG_DIR", str(ROOT / ".ultralytics"))
os.environ.setdefault("YOLO_AUTOINSTALL", "false")

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--epochs",type=int,default=25)
    args=parser.parse_args()
    import torch
    from ultralytics import YOLO
    torch.set_num_threads(4)
    dataset=ROOT / "data/synthetic/dataset.yaml"
    if not dataset.is_file():
        raise SystemExit("Export Unity images first: Companion > 2. Export synthetic training images")
    model=YOLO("yolo11n.pt")
    model.train(data=str(dataset),epochs=args.epochs,imgsz=320,batch=16,device="cpu",workers=0,
                project=str(ROOT / "runs"),name="elder",exist_ok=True,seed=723,deterministic=True,
                freeze=10,patience=10,cache=True,plots=True,mosaic=0.3,close_mosaic=5,
                degrees=0,translate=0.08,scale=0.2,fliplr=0.5,flipud=0,hsv_h=0.01,hsv_s=0.15,hsv_v=0.15)
    ROOT.joinpath("models").mkdir(exist_ok=True)
    best=Path(model.trainer.best)
    shutil.copy2(best,ROOT / "models/elder.pt")
    metrics=YOLO(str(ROOT / "models/elder.pt")).val(data=str(dataset),imgsz=320,device="cpu",workers=0,plots=True,project=str(ROOT / "runs"),name="validation")
    (ROOT/"artifacts/model-metrics.json").write_text(json.dumps(metrics.results_dict,indent=2))
    print("MODEL_READY",ROOT / "models/elder.pt")
if __name__=="__main__":main()
