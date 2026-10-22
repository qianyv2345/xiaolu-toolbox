"""Local OCR JSON-lines worker. It has no desktop input or network commands."""
import contextlib
import hashlib
import json
from pathlib import Path
import sys
import time

sys.stdout.reconfigure(encoding='utf-8', errors='strict')
sys.stdin.reconfigure(encoding='utf-8', errors='strict')
ROOT = Path(__file__).resolve().parent


def load_engine():
    manifest = json.loads((ROOT / 'models/manifest.json').read_text(encoding='utf-8'))
    for entry in manifest['models']:
        if hashlib.sha256((ROOT / 'models' / entry['file']).read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('OCR model checksum mismatch: ' + entry['file'])
    with contextlib.redirect_stdout(sys.stderr):
        from rapidocr import RapidOCR, EngineType, ModelType, OCRVersion
        params = {'Global.use_cls': False, 'Global.text_score': 0.45,
                  'Det.limit_side_len': 1280, 'Det.limit_type': 'max',
                  'EngineConfig.onnxruntime.intra_op_num_threads': 2,
                  'EngineConfig.onnxruntime.inter_op_num_threads': 1}
        for stage, filename in [('Det', 'ch_PP-OCRv5_det_mobile.onnx'),
                                ('Rec', 'ch_PP-OCRv5_rec_mobile.onnx'),
                                ('Cls', 'ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx')]:
            params.update({f'{stage}.engine_type': EngineType.ONNXRUNTIME,
                           f'{stage}.model_type': ModelType.MOBILE,
                           f'{stage}.ocr_version': OCRVersion.PPOCRV5,
                           f'{stage}.model_path': str(ROOT / 'models' / filename)})
        engine = RapidOCR(params=params)
    return engine


def main():
    engine = load_engine()
    if '--check' in sys.argv:
        import importlib.metadata as metadata
        import numpy as np
        with contextlib.redirect_stdout(sys.stderr):
            engine(np.full((128, 256, 3), 255, dtype=np.uint8))
        print(json.dumps({'ok': True, 'rapidocr': metadata.version('rapidocr'),
                          'onnxruntime': metadata.version('onnxruntime'), 'network_required': False}))
        return
    print(json.dumps({'ready': True}), flush=True)
    for line in sys.stdin:
        try:
            request = json.loads(line)
            if request.get('action') == 'exit':
                break
            image = Path(request['image'])
            if not image.is_file() or image.suffix.lower() not in ('.png', '.bmp', '.jpg'):
                raise ValueError('Expected an existing local image file')
            started = time.monotonic()
            with contextlib.redirect_stdout(sys.stderr):
                result = engine(str(image), use_cls=False)
            items = []
            if result.boxes is not None and result.txts is not None:
                for box, text, score in zip(result.boxes, result.txts, result.scores):
                    points = box.tolist()
                    xs, ys = zip(*points)
                    items.append({'text': text, 'score': float(score),
                                  'x': int(min(xs)), 'y': int(min(ys)),
                                  'width': int(max(xs)-min(xs)), 'height': int(max(ys)-min(ys))})
            print(json.dumps({'ok': True, 'items': items, 'seconds': time.monotonic()-started},
                             ensure_ascii=False), flush=True)
        except Exception as error:
            print(json.dumps({'ok': False, 'error': str(error)}, ensure_ascii=False), flush=True)


if __name__ == '__main__':
    main()
