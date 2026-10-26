'use strict';
const assert = require('node:assert/strict');
const {duplicate, payload, equivalent} = require('../plugins/helios-extension/modules/copy/core.js');
const sample = {id: 10, chapter_id: 5, clip_number: 2, sort_order: 2, version: 7, duration: 15,
  prompt: '【场景】夜\n@角色「原文。」', voice_direction: '低声', bgm_prompt: '', sfx_prompt: '风声', mode: 'normal',
  detected_refs: [{type: 'character', id: 30, lookboardId: 41, lookboard: '夜装'}, {type: 'location', id: 31}, {type: 'item', id: 32}],
  manual_refs: [{type: 'image', url: 'project/image.png', asset_uri: 'asset://test', display_url: 'signed-old'}], dismissed_refs: [],
  video_url: 'do-not-copy.mp4', generation_status: 'completed', first_frame_url: 'generated.png'};
let count = 0;
async function test(name, run) {await run(); count++; console.log('PASS ' + name);}
function harness(options = {}) {
  let clips = [structuredClone(sample)], calls = [], gets = 0;
  return {calls, clips: () => clips,
    request: async (method, path, data) => {
      calls.push({method, path, data: structuredClone(data)});
      if (method === 'GET') {
        gets++;
        if (gets === 2 && options.edited) clips[1].prompt = 'other member edit';
        if (gets === 3 && options.mismatch) clips[1].detected_refs[0].lookboardId = 999;
        if (gets === 3 && options.signed) clips[1].manual_refs[0].display_url = 'signed-new';
        return {clips: structuredClone(clips)};
      }
      if (method === 'POST') {
        if (options.postError) throw new Error('network uncertain');
        const created = {id: 11, chapter_id: 5, clip_number: 3, sort_order: 3, version: 1, prompt: '', duration: data.duration};
        clips.push(created); return options.missingId ? {} : options.nested ? {clip: structuredClone(created)} : structuredClone(created);
      }
      if (method === 'PUT') {
        if (options.putError) throw new Error('conflict');
        assert.equal(path, '/api/v1/chapters/5/clips/11');
        assert.equal(data.version, 1);
        Object.assign(clips[1], structuredClone(data), {version: 2}); return {};
      }
      throw new Error('Unexpected request');
    }};
}
function execute(h, assertContext = () => {}) {
  return duplicate({request: h.request, projectId: 'project', chapterId: 5, sourceId: 10, assertContext});
}
(async () => {
  await test('提示词、造型 ID、手动图和声音完整复制；原分镜保持原值', async () => {
    const h = harness(), result = await execute(h);
    assert.equal(result.newId, 11); assert.deepEqual(h.clips()[0], sample);
    const body = h.calls.find(c => c.method === 'PUT').data;
    assert.deepEqual(body, payload(sample, 1));
    assert.equal(body.detected_refs[0].lookboardId, 41);
    assert.equal(body.video_url, undefined); assert.equal(body.generation_status, undefined); assert.equal(body.first_frame_url, undefined);
    assert.equal(h.calls[1].data.after_clip_id, 10);
    assert.equal(h.calls.filter(c => c.method === 'POST').length, 1);
    assert.equal(h.calls.filter(c => c.method === 'GET').length, 3);
  });
  await test('兼容新增接口 clip 包装', async () => assert.equal((await execute(harness({nested: true}))).newId, 11));
  await test('签名缩略图变化不掩盖实际引用差异', async () => {
    await execute(harness({signed: true}));
    assert.equal(equivalent('manual_refs', [{url:'a'}], [{url:'b'}]), false);
  });
  await test('造型回读不一致准确报错并携带副本 ID', async () => {
    await assert.rejects(execute(harness({mismatch: true})), e => e.newId === 11 && /detected_refs/.test(e.message));
  });
  await test('写入失败保留副本，不删除、不自动重试', async () => {
    const h = harness({putError: true});
    await assert.rejects(execute(h), e => e.newId === 11 && e.createStarted);
    assert.equal(h.calls.filter(c => c.method === 'POST').length, 1);
    assert.equal(h.calls.some(c => c.method === 'DELETE'), false);
  });
  await test('新分镜被他人编辑时不覆盖', async () => {
    const h = harness({edited: true}); await assert.rejects(execute(h), /已被编辑/);
    assert.equal(h.calls.some(c => c.method === 'PUT'), false);
  });
  await test('新增超时不自动再次新增', async () => {
    const h = harness({postError: true}); await assert.rejects(execute(h), e => e.createStarted && e.newId === null);
    assert.equal(h.calls.filter(c => c.method === 'POST').length, 1);
  });
  await test('缺少新 ID 时不猜测或写入原分镜', async () => {
    const h = harness({missingId: true}); await assert.rejects(execute(h), /未返回/);
    assert.equal(h.calls.some(c => c.method === 'PUT'), false);
  });
  await test('切集后停止，不新建分镜', async () => {
    const h = harness(); let n = 0;
    await assert.rejects(execute(h, () => {if (++n === 2) throw new Error('切集');}), e => !e.createStarted);
    assert.equal(h.calls.some(c => c.method === 'POST'), false);
  });
  await test('数据快照无共享引用', async () => {
    const p = payload(sample, 1); p.detected_refs[0].lookboardId = 9;
    assert.equal(sample.detected_refs[0].lookboardId, 41);
    assert.equal(equivalent('detected_refs', null, []), true);
  });
  console.log(`${count} 项复制流程检查通过（模拟后台，未修改 Helios 项目）`);
})().catch(e => {console.error(e); process.exitCode = 1;});
