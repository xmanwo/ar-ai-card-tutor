"""Offline multipart/zone regressions; no model, GPU, camera or cloud calls."""
import sys
import unittest
from pathlib import Path
from unittest.mock import patch
import cv2
import numpy as np
from fastapi.testclient import TestClient
import train_uno_hand  # keep library caches inside the workspace

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'yolo/uno-recognition-2026-11-20'))
import server
import live_scene

def item(box, **extra):
    return dict(raw='lred-3',pretty='red 3',xyxy=box,conf=.9,**extra)

def jpeg(image):
    ok,data=cv2.imencode('.jpg',image)
    assert ok
    return data.tobytes()

class SceneTests(unittest.TestCase):
    def setUp(self):
        server.app.state.model=object();server.app.state.device='cpu'
        self.client=TestClient(server.app)
        self.scene=np.full((300,300,3),160,np.uint8)
        self.crop=self.scene[100:200,:100]
        self.roi='0,100,100,100'
        for name,value in [('HAND_ENHANCE',False),('CAPTURE_DIR',None)]:
            p=patch.object(server,name,value);p.start();self.addCleanup(p.stop)
        p=patch.object(live_scene,'annotate_ownership',side_effect=lambda image,ds:ds)
        p.start();self.addCleanup(p.stop)
        p=patch.object(server.detector,'detect_multiscale',side_effect=[
            [item((5,5,25,25))],
            [item((20,120,40,140)),item((180,20,200,40)),
             item((105,220,125,240),owner_box=[80,150,150,250])]])
        self.detect=p.start();self.addCleanup(p.stop)

    def send(self, dual=True, target='hand'):
        files={'file':('hand.jpg',jpeg(self.crop),'image/jpeg')}
        if dual:files['scene_file']=('scene.jpg',jpeg(self.scene),'image/jpeg')
        return self.client.post('/detect',files=files,data={'scan_target':target,'hand_roi':self.roi},headers={'X-Frame-Id':'73'})

    def test_manual_request_remains_legacy(self):
        result=self.send(False).json()
        self.assertNotIn('live_scene_version',result)
        self.assertNotIn('owner_bbox_xyxy',result['detections'][0])
        self.assertEqual(self.detect.call_count,1)

    def test_same_frame_dual_view_masks_green_and_rejects_crossing_body(self):
        response=self.send();self.assertEqual(response.status_code,200,response.text)
        result=response.json()
        self.assertEqual((result['frame_id'],result['scene_width'],result['scene_height']),(73,300,300))
        self.assertEqual(result['detections'][0]['bbox_xyxy'],[5,5,25,25])
        self.assertEqual([x['bbox_xyxy'] for x in result['table_detections']],[[180,20,200,40]])
        sent=self.detect.call_args_list[1].args[1]
        self.assertEqual(np.count_nonzero(sent[100:200,:100]),0)
        self.assertTrue(np.all(sent[:80]>150))
        self.assertTrue(np.all(self.scene==160))

    def test_bad_roi_and_wrong_crop_never_infer(self):
        for roi in ('-1,0,100,100','0,0,301,100','0,100,90,100','0,100,100','0,100,10,10'):
            with self.subTest(roi=roi):
                self.roi=roi
                self.assertEqual(self.send().status_code,422)
        self.detect.assert_not_called()

    def test_discard_does_not_use_hand_scene_extension(self):
        self.assertEqual(self.send(target='discard').status_code,422)
        self.detect.assert_not_called()

    def test_roi_boundary_margin(self):
        roi=(100,100,100,100)
        self.assertTrue(live_scene.intersects((90,120,101,140),roi))
        self.assertTrue(live_scene.intersects((90,120,99,140),roi,4))
        self.assertFalse(live_scene.intersects((20,120,90,140),roi,4))

class OwnershipTests(unittest.TestCase):
    def test_two_indices_share_body_but_two_full_cards_stay_separate(self):
        from check_corner_ownership import render
        for repeated in (False,True):
            image,raw=render('lblue-5',25,repeated)
            result=live_scene.annotate_ownership(image,raw)
            self.assertTrue(all(x.get('duplicate_suspect') for x in result))
            owners={tuple(round(n) for n in x['owner_box']) for x in result}
            self.assertEqual(len(owners),2 if repeated else 1)

if __name__=='__main__':unittest.main()
