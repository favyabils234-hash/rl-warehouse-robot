# PPO configuration: every value explained (criterion 9)

File: [`config/E0_baseline_draft.yaml`](../config/E0_baseline_draft.yaml). It is a draft until Stage 10, when it is frozen as `config/E0_baseline.yaml` before experiments E1–E3 start. The Stage 7 pilot runs (`config/stage7/`) use exactly these hyperparameters; only `max_steps` and the level differ.

Field names and defaults were checked against the ML-Agents `release/4.2.0` trainer source installed in this project.

## What PPO does with these settings (one paragraph)
48 robots (6 Unity processes × 8 areas) all use the same policy network. Each robot's experience is cut into pieces of `time_horizon` steps and added to one shared buffer. When the buffer holds `buffer_size` steps, PPO computes advantages with GAE (`gamma`, `lambd`), then makes `num_epoch` passes over the buffer in mini-batches of `batch_size`. Each gradient step is limited by the clip range `epsilon` and pushed towards exploration by the entropy bonus `beta`. The buffer is then emptied and collection continues with the updated policy.

## Values
| Parameter | Value | ML-Agents default | Why this value for this task |
|---|---|---|---|
| `trainer_type` | `ppo` | `ppo` | The course algorithm; on-policy and stable with continuous actions. |
| `batch_size` | 1024 | 1024 | Continuous actions give noisy gradients; large mini-batches average the noise out. The ML-Agents guide recommends 512–5120 for continuous actions. |
| `buffer_size` | 10 240 | 10 240 | 10 mini-batches per update. With 48 robots at ≈ 2 500 steps/s the buffer fills in about 4 s, so updates are frequent but each one uses many episodes from different areas and tasks. |
| `learning_rate` | 3e-4, `linear` schedule | 3e-4, linear | A well-tested middle value for Adam with PPO. The linear decay to 0 at `max_steps` makes late updates smaller, which steadies the final policy. Tested in E1 (1e-3). |
| `beta` | 5e-3 (decays linearly) | 5e-3 | Entropy bonus: keeps the action distribution wide early so the robot tries turning, strafing and driving before settling on a strategy. Checked via the `Policy/Entropy` graph, which should fall slowly, not collapse. |
| `epsilon` | 0.2 (decays linearly) | 0.2 | PPO's clip range: one update may change each action probability ratio by at most ±20 %. Prevents one bad batch from destroying a good policy. |
| `lambd` | 0.95 | 0.95 | GAE λ: balances bias (low λ, relies on the value estimate) against variance (high λ, relies on actual returns). 0.95 is the standard compromise. |
| `num_epoch` | 3 | 3 | Passes over each buffer. More passes reuse data more, but the data comes from the old policy; with 3 the clipping rarely has to step in. |
| `normalize` | true | false | The 8 vector observations have different scales (a 0/1 flag, a direction vector, distance ÷ 30 m, speeds, time left). Running normalisation puts them on a common scale. The 294 ray values are already in [0, 1]. |
| `hidden_units` | 256 | 128 | 302 inputs (294 ray values + 8 task values) into 128 units would be a strong bottleneck. Tested in E3 (128). |
| `num_layers` | 2 | 2 | Enough for a reactive navigation policy without memory; deeper networks train more slowly. |
| `gamma` | 0.99 | 0.99 | Rewards arrive hundreds of decisions after the choices that earned them (a delivery takes 10–25 s = 100–250 decisions). 0.99 looks ahead about 100 decisions (1 / (1 − γ)); the course's 0.9 would look ahead only ≈ 10. Optional experiment E4 tests 0.9. |
| `strength` (extrinsic) | 1.0 | 1.0 | Only one reward signal (no curiosity), so its scale stays as designed in `WarehouseRewards.cs`. |
| `time_horizon` | 128 | 64 | Steps of experience per piece before bootstrapping from the value estimate. Episodes are up to 400 decisions; 128 lets more of the actual return be used before the value estimate takes over. |
| `max_steps` | 10 M (provisional) | 500 k | At the sustained training rate measured in Stage 7 (≈ 2 000 steps/s) a run takes ≈ 83 min, which allows 3 seeds per experiment (D33, D36). Levels 0–1 need under 1 M steps; the rest is for the harder levels. Confirmed or changed once after Stages 8–9, before E0 is frozen. |
| `summary_freq` | 20 000 | 50 000 | A TensorBoard point every ≈ 8 s of training; enough points for smooth curves in a 1-hour run. |
| `checkpoint_interval` | 250 000 | 500 000 | 40 checkpoints in 10 M steps (the last 5 are kept), so a crashed or degraded run can be evaluated or resumed from a recent point. |
| `keep_checkpoints` | 5 | 5 | Disk space. |

## Curriculum (`environment_parameters: level`)
The `level` parameter is read by every robot at every episode start (Stage 5). The draft uses ML-Agents' curriculum measured by **training progress** (fraction of `max_steps`): L0 until 5 %, L1 until 8 %, then L2 (decision D34). A progress schedule gives every experiment and seed exactly the same lessons at the same steps, so differences between experiments come from the hyperparameter. The thresholds come from the Stage 7 pilots: level 0 needs ≈ 0.3–0.4 M steps, level 1 under 0.1 M more ([Stage 7](stages/stage-07-first-training.md)). Lessons for levels 3–4 are added in Stages 8–9.

## Values that are NOT hyperparameters but fixed for all experiments
- The reward function (`WarehouseRewards.cs`, decision D23) and `MaxStep` 2000 (40 s).
- The parallel setting `--num-envs 6 --num-areas 8 --no-graphics` (D30).
- Decision period 5 (10 decisions per simulated second).
