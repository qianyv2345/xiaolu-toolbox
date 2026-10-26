(function (root) {
  'use strict';
  const fields = ['prompt', 'voice_direction', 'bgm_prompt', 'sfx_prompt', 'duration',
    'detected_refs', 'manual_refs', 'dismissed_refs'];
  const clone = value => JSON.parse(JSON.stringify(value));
  function payload(source, version) {
    if (!Number.isInteger(version)) throw new Error('新分镜版本无效');
    const result = {version};
    for (const field of fields) if (source[field] !== undefined) result[field] = clone(source[field]);
    return result;
  }
  function canonical(value) {
    if (Array.isArray(value)) return value.map(canonical);
    if (value && typeof value === 'object') return Object.fromEntries(Object.keys(value).sort().map(k => [k, canonical(value[k])]));
    return value;
  }
  function equivalent(field, a, b) {
    if (['detected_refs', 'manual_refs', 'dismissed_refs'].includes(field)) {
      // Signed thumbnail URLs are presentation data refreshed by the server.
      const clean = v => (v || []).map(r => {
        if (!r || typeof r !== 'object') return r;
        const copy = {...r}; delete copy.display_url; return copy;
      });
      a = clean(a); b = clean(b);
    }
    return JSON.stringify(canonical(a)) === JSON.stringify(canonical(b));
  }
  async function duplicate({request, projectId, chapterId, sourceId, assertContext, onCreated}) {
    let newId = null, createStarted = false;
    const listPath = `/api/v1/chapters/${chapterId}/clips`;
    try {
      assertContext();
      const before = (await request('GET', listPath)).clips;
      if (!Array.isArray(before)) throw new Error('分镜列表格式已变化');
      const source = before.find(c => c.id === sourceId);
      if (!source || source.chapter_id !== chapterId) throw new Error('原分镜已移除或不属于当前集');
      if (!Number.isFinite(source.duration) || !Number.isFinite(source.sort_order) || !Number.isInteger(source.clip_number)) throw new Error('原分镜数据不完整');
      const data = clone(source);
      assertContext(); createStarted = true;
      const created = await request('POST', `/api/v1/projects/${projectId}/chapters/${chapterId}/clips`, {
        clip_number: data.clip_number + 1, sort_order: data.sort_order + 1,
        duration: data.duration, mode: data.mode || 'normal', after_clip_id: data.id
      });
      newId = created.clip?.id ?? created.id;
      // Never guess the new ID from numbering: another member may insert concurrently.
      if (!Number.isInteger(newId) || before.some(c => c.id === newId)) throw new Error('新增接口未返回可识别的新分镜 ID');
      onCreated?.(newId);
      const current = (await request('GET', listPath)).clips;
      const target = current?.find(c => c.id === newId);
      if (!target || target.chapter_id !== chapterId) throw new Error('未能回读新分镜');
      if (target.prompt || target.detected_refs?.length || target.manual_refs?.length) throw new Error('新分镜已被编辑，停止写入');
      await request('PUT', `${listPath}/${newId}`, payload(data, target.version));
      const after = (await request('GET', listPath)).clips;
      const saved = after?.find(c => c.id === newId);
      if (!saved) throw new Error('保存后找不到副本');
      const mismatches = fields.filter(f => data[f] !== undefined && !equivalent(f, data[f], saved[f]));
      if (mismatches.length) throw new Error('回读不一致：' + mismatches.join('、'));
      return {clips: after, newId, number: saved.clip_number};
    } catch (error) {
      error.newId = newId; error.createStarted = createStarted;
      throw error;
    }
  }
  const api = {fields, payload, equivalent, duplicate};
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.XiaoluHeliosCopyCore = api;
})(typeof window === 'undefined' ? globalThis : window);
