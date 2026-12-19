"""Export-only specialization of AlphaDefect's v29 forward pass to one public frame.

Adapted from game-v0.115.0/python/sts2rl/{model,features}.py, MIT.
No privileged value pathway, search, training loss, rollout or learned update
is needed for a direct action. Keep only the policy computation.
"""
from __future__ import annotations

import torch
from torch import nn
from torch.nn import functional as F


def squash(x):
    return x.sign() * torch.log1p(x.abs().clamp(max=10000))


def indices(mask):
    return torch.nonzero(mask, as_tuple=False).flatten()


def with_dummy(mask):
    # Empty GEMM inputs are unsupported by some runtimes. Include the global
    # record as a sentinel with zero contribution for optional record groups.
    return torch.cat((indices(mask), mask.new_zeros(1, dtype=torch.long)))


def scatter_add(base, rows, update):
    # Duplicate owners are common, so ordinary index assignment is incorrect.
    return base.scatter_add(0, rows[:, None].expand_as(update), update)


class Table(nn.Module):
    """Gather only rows used by the current frame. INT8 uses per-block scales."""

    def __init__(self, weight, int8, group=32):
        super().__init__()
        self.int8 = int8
        self.width = weight.shape[-1]
        if int8:
            rows = weight.reshape(len(weight), -1, group)
            scale = rows.abs().amax(-1, keepdim=True).clamp(min=1e-12) / 127
            self.register_buffer("scale", scale)
            weight = torch.round(rows / scale).clamp(-127, 127).to(torch.int8)
        self.register_buffer("weight", weight)

    def forward(self, idx):
        result = self.weight[idx]
        if self.int8:
            result = (result.float() * self.scale[idx]).flatten(-2)
        return result


class DirectGraph(nn.Module):
    def __init__(self, net, int8=False):
        super().__init__()
        from sts2rl import model
        self.ops = model
        self.net = net
        cfg = net.cfg
        if (cfg.d, cfg.heads, cfg.layers, cfg.vocab_size, cfg.obs_v29, cfg.macro_attend,
                cfg.recycle, cfg.future_head) != (256, 4, 6, 4096, True, False, False, True):
            raise ValueError("Unexpected policy configuration")
        # Fold the mapped content projection into learned ID tensors here.
        # No source catalog, labels, or hidden-state channels go into ONNX.
        with torch.no_grad():
            projected = net._content()
            self.token_id = Table(net.id_emb.weight + projected, int8)
            self.token_aux = Table(net.aux_emb.weight + projected, int8)
            self.gain = Table(net.aux_emb.weight * net.gain_gate, int8)
            for name in ("enc_next", "enc_bag", "enc_seen", "hist_n_emb", "hist_e_emb",
                         "boss_emb", "boss2_emb", "cand_id_emb"):
                setattr(self, name, Table(getattr(net, name).weight.detach(), int8))

    def embed(self, tokens, tf):
        n, ops = self.net, self.ops
        kind, ids, zone, _, aux = tokens.unbind(-1)
        x, v15 = ops._split_v15(tf[:, :20], kind)
        x, v16 = ops._split_v16(x, kind)
        x, v17 = ops._split_v17(x, kind)
        x, v18 = ops._split_v18(x, kind)
        x, v19 = ops._split_v19(x, kind)
        x, v14 = ops._split_v14(x, kind)
        x, v13 = ops._split_v13(x, kind)
        x, v11 = ops._split_v11(x, kind)
        type_embed = n.kind_emb(kind.clamp(0, 15))
        e = (self.token_id(ids) + self.token_aux(aux) + type_embed + n.zone_emb(zone.clamp(0, 18))
             + n.feat(x[:, :16]) + n._feat_tail(x, kind))
        extra = n.feat_v11(v11)
        e = torch.where((kind == 15)[:, None], extra + type_embed, e + extra)
        e = e + n.feat_v13(v13) + n.feat_v14(v14) + n.feat_v15(v15) + n.feat_v16(v16[:, 12:15])
        e = e + n.pw_order(v17[:, 7:8]) + n.map_v18(v18[:, 16:19])
        e = e + n.feat_v19(torch.cat([v19[:, 8:12], v19[:, 16:20]], -1)) + n.feat_v27(tf[:, 20:22])
        by_kind = (kind[:, None] == torch.arange(16)[None, :]).to(tf.dtype)
        return e + n.feat_v29((by_kind[:, :, None] * tf[:, None, 22:30]).flatten(1))

    def global_features(self, h):
        n = self.net
        boss = h[16:18].clamp(0, 4095)
        last = h[21:23].clamp(0, 4095)
        data = h.float()
        draw = torch.stack([data[26], data[27] * (data[11] > 0) / 10])
        return (self.boss_emb(boss).sum(0) + self.boss2_emb(boss[1])
                + n.hist_lin(squash(data[18:21])) + self.hist_n_emb(last[0])
                + self.hist_e_emb(last[1]) + n.stage_lin(data[24:26]) + n.draw_lin(draw)
                + n.shop_lin(data[28:30] / data.new_tensor([5, 300]))
                + n.v18_lin(data[30:32] / data.new_tensor([3, 10])) + n.v19_lin(data[32:34] / 10))

    def attend(self, x):
        # A single frame has no batch padding. Explicit head dimensions
        # prevent a tracer from freezing sequence length at the example size.
        for layer in self.net.encoder.layers:
            a = layer.self_attn
            qkv = F.linear(layer.norm1(x), a.in_proj_weight, a.in_proj_bias)
            q, k, v = qkv.reshape(-1, 3, 4, 64).permute(1, 2, 0, 3).unbind(0)
            att = ((q / 8) @ k.transpose(1, 2)).softmax(-1)
            x = x + a.out_proj((att @ v).transpose(0, 1).reshape(-1, 256))
            x = x + layer.linear2(F.relu(layer.linear1(layer.norm2(x))))
        return self.net.norm(x)

    def forward(self, header, tokens, token_features, candidates, candidate_features):
        n = self.net
        kind, ids, zone, owner, _ = tokens.unbind(-1)
        tf, cf = squash(token_features), squash(candidate_features)
        e = self.embed(tokens, tf)
        gain = (kind == 9) & (token_features[:, 15] > 0)
        item_id = token_features[:, 15].round().clamp(0, 4095).long()
        e = e + self.gain(item_id) * gain[:, None].float()
        encounter = with_dummy(kind == 16)
        eid, ef = ids[encounter], tf[encounter]
        encounter_sum = (self.enc_next(eid) * ef[:, 5:6] + self.enc_bag(eid) * ef[:, 4:5]
                         + self.enc_seen(eid) * ef[:, 3:4])
        glob = e[:1] + self.global_features(header)[None, :]
        glob = glob + (encounter_sum * (encounter > 0)[:, None].float()).sum(0, keepdim=True)
        e = torch.cat([glob, e[1:]], 0)

        bound = (kind == 3) | (kind == 15)
        power_idx = with_dummy(bound & (owner >= 0))
        move_idx = with_dummy((kind == 10) & (owner >= 0))
        p = e[power_idx]
        p = p + n.bind_pw_out(F.gelu(n.bind_pw_in(p)))
        for col, gate in [(19, n.ret_gate), (18, n.bridge_gate), (17, n.shop_gate)]:
            active = (kind[power_idx] == 3) & (tf[power_idx, col] > 0)
            p = torch.where(active[:, None], p * gate, p)
        moves = n.move_out(F.gelu(n.move_in(e[move_idx])))
        e = scatter_add(e, owner[power_idx].clamp(min=0), p * (power_idx > 0)[:, None].float())
        e = scatter_add(e, owner[move_idx].clamp(min=0), moves * (move_idx > 0)[:, None].float())

        card = (kind == 4) & (zone >= 4) & (zone <= 7)
        relic = (kind == 5) & (zone == 1)
        pooled = card | relic
        src = with_dummy(pooled)
        pool_id = torch.where(card, zone - 4, 4)[src]
        valid = (src > 0).float()[:, None]
        vt = e[src]
        vt = vt + n.bind_pool_out(F.gelu(n.bind_pool_in(vt)))
        sums = scatter_add(e.new_zeros(5, 256), pool_id, vt * valid)
        counts = scatter_add(e.new_zeros(5, 1), pool_id, valid)
        pools = sums / counts.clamp(min=1) + n.pool_emb + torch.log1p(counts) * n.pool_n
        core = ~(bound | (kind == 10) | (kind == 16) | pooled)
        core_idx = indices(core)
        x = self.attend(torch.cat((e[core_idx], pools.reshape(5, 256)), 0))
        ctx = scatter_add(e.new_zeros(e.shape), core_idx, x[:-5])
        g = x.mean(0) + n.dec_emb(header[1]) + n.mode_emb.weight[1]

        def ref(idx):
            safe = idx.clamp(min=0)
            r = torch.where(core[safe, None], ctx[safe], e[safe])
            return torch.where((idx >= 0)[:, None], r, n.none_ref)

        ci = candidates
        a = n.act_emb(ci[:, 0]) + self.cand_id_emb(ci[:, 3]) + n.cand_feat(cf[:, :4])
        a = a + n._cand_tail(cf[:, 4:8], ci[:, 0]) + n.cand_v19(cf[:, 8:12]) + n.cand_v26(cf[:, 12:14])
        macro = (header[11] == 0) & (header[1] != 1)
        mac = macro.float()
        a = a + n.cand_v29(torch.cat((cf[:, 14:20] * (1 - mac), cf[:, 14:20] * mac), -1))
        z = torch.cat([ref(ci[:, 1]), ref(ci[:, 2]), a, g.expand_as(a)], -1)
        combat = n.cand_mlp(z) + n.fh_res(n.fh_pred(z))
        return torch.where(macro, n.cand_mlp_m(z), combat).squeeze(-1).softmax(0)
