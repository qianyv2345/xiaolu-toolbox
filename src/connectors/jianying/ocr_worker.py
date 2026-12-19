"""Local OCR JSON-lines worker. It has no desktop input or network commands."""
import base64
import contextlib
import hashlib
import json
from pathlib import Path
import sys
import time

sys.stdout.reconfigure(encoding='utf-8', errors='strict')
sys.stdin.reconfigure(encoding='utf-8', errors='strict')
ROOT = Path(__file__).resolve().parent


def load_engine(version=6):
    if version not in (5, 6):
        raise ValueError('Unsupported OCR model')
    v6 = version == 6
    directory = ROOT / 'models' / 'timeline-v6' if v6 else ROOT / 'models'
    manifest = json.loads((directory / 'manifest.json').read_text(encoding='utf-8'))
    for entry in [*manifest['models'], manifest['dictionary']]:
        if hashlib.sha256((directory / entry['file']).read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('OCR model checksum mismatch: ' + entry['file'])
    with contextlib.redirect_stdout(sys.stderr):
        from rapidocr import RapidOCR, EngineType, ModelType, OCRVersion
        params = {'Global.use_cls': False, 'Global.text_score': 0.45,
                  'Det.limit_side_len': 1280, 'Det.limit_type': 'max',
                  'EngineConfig.onnxruntime.intra_op_num_threads': 2,
                  'EngineConfig.onnxruntime.inter_op_num_threads': 1}
        if v6:
            params['Rec.rec_keys_path'] = str(directory / manifest['dictionary']['file'])
        for stage, filename in [('Det', 'ch_PP-OCRv5_det_mobile.onnx'),
                                ('Rec', 'ch_PP-OCRv5_rec_mobile.onnx')]:
            params.update({f'{stage}.engine_type': EngineType.ONNXRUNTIME,
                           f'{stage}.model_type': ModelType.SMALL if v6 else ModelType.MOBILE,
                           f'{stage}.ocr_version': OCRVersion.PPOCRV6 if v6 else OCRVersion.PPOCRV5,
                           f'{stage}.model_path': str(directory / (stage.lower()+'.onnx' if v6 else filename))})
        engine = RapidOCR(params=params)
    return engine


def main():
    engines = {}
    if '--check' in sys.argv:
        import importlib.metadata as metadata
        import numpy as np
        with contextlib.redirect_stdout(sys.stderr):
            for version in (6, 5):
                load_engine(version)(np.full((128, 256, 3), 255, dtype=np.uint8))
        print(json.dumps({'ok': True, 'rapidocr': metadata.version('rapidocr'),
                          'onnxruntime': metadata.version('onnxruntime'), 'network_required': False}))
        return
    if '--preload-model' in sys.argv:
        version = int(sys.argv[sys.argv.index('--preload-model') + 1])
        engines[version] = load_engine(version)
    print(json.dumps({'ready': True}), flush=True)
    for line in sys.stdin:
        try:
            request = json.loads(line)
            if request.get('action') == 'exit':
                break
            if 'image_base64' in request and request['image_base64']:
                import cv2
                import numpy as np
                raw = base64.b64decode(request['image_base64'])
                target = cv2.imdecode(np.frombuffer(raw, np.uint8), cv2.IMREAD_COLOR)
                if target is None:
                    raise ValueError('Failed to decode base64 image')
            else:
                image = Path(request['image'])
                if not image.is_file() or image.suffix.lower() not in ('.png', '.bmp', '.jpg', '.jpeg'):
                    raise ValueError('Expected an existing local image file')
                target = str(image)
            started = time.monotonic()
            with contextlib.redirect_stdout(sys.stderr):
                version = request.get('model', 6)
                if version not in engines:
                    engines[version] = load_engine(version)
                result = engines[version](target, use_cls=False)
            items = []
            if result.boxes is not None and result.txts is not None:
                for box, text, score in zip(result.boxes, result.txts, result.scores):
                    points = box.tolist()
                    xs, ys = zip(*points)
                    items.append({'text': text, 'score': float(score),
                                  'x': int(min(xs)), 'y': int(min(ys)),
                                  'width': int(max(xs)-min(xs)), 'height': int(max(ys)-min(ys))})
            print(json.dumps({'ok': True, 'model': 'v'+str(version), 'items': items, 'seconds': time.monotonic()-started},
                             ensure_ascii=False), flush=True)
        except Exception as error:
            print(json.dumps({'ok': False, 'error': str(error)}, ensure_ascii=False), flush=True)


if __name__ == '__main__':
    main()
