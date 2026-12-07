# Autonomous Warehouse Robot: Navigation and Package Delivery with PPO

University of Debrecen, Introduction to Reinforcement Learning. Individual project.

A robot in a 3D Unity warehouse learns, through reinforcement learning (PPO, Unity ML-Agents), to find an assigned package, collect it and deliver it to the assigned station while avoiding shelves, static obstacles and moving robots.

> **Status: Stage 7 complete (first training: own PPO configuration with every value explained; the robot learned level 0 from scratch in ≈ 0.3 M steps and delivers in 200/200 fixed open-room evaluation tasks; with racks it still fails, which is Stage 8).** Stage 6 set the parallel setting (6 processes × 8 areas). This README grows with each stage. Stage guides: [`docs/stages/`](docs/stages/).

![Warehouse area](docs/evidence/stage1/stage1-overview.png)

## Planned design (summary)
- **Actions:** 3 continuous values in [-1, 1]: forward/back, strafe left/right, rotate.
- **Sensors:** `RayPerceptionSensor3D`, 21 rays over 360°, plus 8 numeric observations (carrying flag, goal direction and distance, own velocity, time left).
- **Task:** two phases (collect → deliver) with random packages, stations, obstacles, layouts and moving robots, introduced progressively over 5 levels.
- **Parallel training:** several independent warehouse areas per Unity process (`--num-areas`) and several processes (`--num-envs`).
- **Experiments:** baseline PPO configuration (E0) vs. learning rate (E1), batch size (E2) and network size (E3), compared in TensorBoard and by delivery success, collisions and completion time.

## Repository layout
| Path | Contents |
|---|---|
| `unity/WarehouseRobot/` | Unity 6000.6.3f1 project |
| `config/` | PPO training configurations (YAML) |
| `results/` | ML-Agents output per run: `configuration.yaml`, TensorBoard event files, run logs, final model |
| `evaluation/` | Evaluation results (CSV) |
| `docs/` | Setup, decisions, problems, rubric compliance, evidence |
| `env/` | Pinned Python versions |
| `tools/` | Helper scripts: `benchmark_parallel.py`, `summarize_benchmark.py` (Stage 6), `export_tensorboard.py` (Stage 7) |

## Parallel training (Stage 6)
Every training run uses 6 headless Unity processes with 8 warehouse areas each (48 robots, one shared policy). Measured: 2 727 steps/s, 7.2× a single area ([benchmark](docs/stages/stage-06-parallel-benchmark.md)).
```bash
conda activate mlagents
mlagents-learn <config>.yaml --env builds/warehouse/WarehouseTraining.app \
  --num-envs 6 --num-areas 8 --no-graphics --run-id <run-id> --seed <seed>
```

## Setup
See [`docs/setup.md`](docs/setup.md) for the verified versions and step-by-step installation.

## TensorBoard
```bash
conda activate mlagents
tensorboard --logdir results
```
