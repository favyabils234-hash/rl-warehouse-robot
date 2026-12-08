# PPO configuration: every value explained (rubric point 9)

File: [`config/experiments/E0_baseline.yaml`](../config/experiments/E0_baseline.yaml). It has the same layout as the course's `10-Continuous/config.yaml` (`behaviors → WarehouseRobot → trainer_type / hyperparameters / network_settings / reward_signals`). The two variations, `E1_lr_1e-4.yaml` and `E2_layers_3.yaml`, each change exactly one line.

## What PPO does with these settings
All 48 robots (6 Unity processes × 8 rooms) share one policy network. Their experience goes into one buffer. When it holds `buffer_size` steps, PPO:
1. computes the advantages (GAE, using `gamma` and `lambd`);
2. makes `num_epoch` passes over the buffer in mini-batches of `batch_size`;
3. limits each update with the clip range `epsilon`, and adds the entropy bonus `beta` so the robot keeps exploring;
4. empties the buffer (PPO is on-policy).

## Values
| Parameter | E0 value | Course config (10-Continuous) | Why this value |
|---|---|---|---|
| `trainer_type` | `ppo` | `ppo` | The course algorithm. |
| `batch_size` | 1024 | 512 | Continuous actions give noisy gradients, and bigger mini-batches average out the noise. ML-Agents suggests 512–5120 for continuous actions. |
| `buffer_size` | 10240 | 10000 | About the same as the course: 10 mini-batches per update. |
| `learning_rate` | 3e-4, linear decay | 1e-4 | The ML-Agents default; the course value 1e-4 is tested in **E1**. |
| `beta` | 5e-3 | 5e-3 (default) | Entropy bonus: keeps the robot trying different actions early on. |
| `epsilon` | 0.2 | 0.2 (default) | PPO clip: one update may change an action probability by at most ±20 %. |
| `lambd` | 0.95 | 0.95 (default) | GAE λ: balance between bias and variance. |
| `num_epoch` | 3 | 3 | Same as the course. |
| `normalize` | true | true | Same as the course: the 5 vector observations are put on a common scale. |
| `hidden_units` | 256 | 256 | Same as the course. |
| `num_layers` | 2 | 3 | The ML-Agents default is 2; the course value 3 (a bigger network) is tested in **E2**. |
| `gamma` | 0.99 | 0.9 | A delivery takes 100–250 decisions. γ = 0.99 looks about 100 decisions ahead (1/(1−γ)); the course's 0.9 looks only about 10 ahead, too short to connect driving now with the delivery reward later. |
| `strength` | 1.0 | 1.0 | One reward signal only. |
| `time_horizon` | 128 | 64 | Episodes are up to 400 decisions long, so longer pieces use more of the real return. |
| `max_steps` | 5 000 000 | 1e7 | The course's `config.yaml` says "DO NOT go beyond 5M in most cases", so each experiment stops at 5 M (25–33 min here). The final model `E0_continued` adds 3 M steps at full difficulty (8 M in total), because E0 was still getting stuck behind racks (problem P15). |
| `summary_freq` | 20 000 | 50 000 | More TensorBoard points, giving smoother curves. |
| `checkpoint_interval` / `keep_checkpoints` | 500 000 / 10 | – | A saved model every 0.5 M steps, all kept. |

The course config also sets `threaded: true`. We keep the default `false`: in threaded mode the policy updates while experience is still being collected, which makes runs harder to compare. The course's `torch_settings: device: cpu` is also left out, because training already runs on the CPU by default here.

## Curriculum (`environment_parameters: racks, pallets`)
`WarehouseAgent.OnEpisodeBegin` reads two parameters: `racks` (0 = racks hidden, 1 = racks present) and `pallets` (how many pallets stand in the room). The YAML curriculum raises them with training progress:

| Steps | Racks | Pallets | What the robot learns |
|---|---|---|---|
| 0 – 0.75 M | hidden (open room) | 0 | the task itself: drive to the package, then to the station |
| 0.75 M – 1.5 M | present | 0 | to drive round the racks through the aisles |
| 1.5 M – 2.5 M | present | 2 | to avoid obstacles |
| 2.5 M – 5 M | present | 4 | the full task |

Why start with an open room: a first run with racks from the start did not learn (reward flat after 0.9 M steps, 2 % success; problem P13). The schedule is set by progress, not by reward, so all three experiments get the same lessons at the same steps. Any difference between them therefore comes from the one changed hyperparameter.

## Fixed for all experiments (not hyperparameters)
- The rewards in `WarehouseAgent.cs` and `MaxStep` 2000 (40 s).
- Decision period 5 (10 decisions per simulated second).
- `--num-envs 6 --no-graphics --seed 1`.
