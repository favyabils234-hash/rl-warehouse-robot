# Defence guide (one-page view of the project)

The *Extra Info* page says: present the project, bring the code, answer theory questions, and send the lecturer a video of the trained agent. This page covers all of it.

## The task in one paragraph
A warehouse robot must **drive to a package**, **collect it** and **deliver it to the assigned station** (A, B or C) without hitting walls, shelves or pallets. Every episode is random:
- where the robot starts and which way it faces
- which of 12 shelf places holds the package
- which station is assigned
- where the 4 pallets stand (4 of 8 floor spots)

The robot learns with **PPO** (Unity ML-Agents 4.2.0). 48 copies of it learn at the same time: 8 rooms in each of 6 Unity processes.

## Walk through the code (the course structure)
`Assets/_Project/Scripts/Agent/WarehouseAgent.cs` has the same methods as `MyAgent.cs` in the course example *10-Continuous*:

| Method | What it does here |
|---|---|
| `Initialize` | gets the `Rigidbody` |
| `OnEpisodeBegin` | reads the curriculum values `racks` and `pallets` → `area.ResetArea(racks, pallets)`; random start position and heading; not carrying |
| `CollectObservations` | 5 numbers: carrying (0/1), goal direction x and z seen from the robot (÷ 30 m), own sideways and forward speed |
| `OnActionReceived` | 3 continuous actions → Rigidbody velocity (forward, sideways) and turn rate; −1/2000 per step; +0.02 per metre closer to the goal |
| `Heuristic` | keyboard: W/S, A/D, Q/E (as `GetAxisRaw` in the course) |
| `OnCollisionEnter` | wall, shelf or pallet → −1, `EndEpisode()` (the course's wall rule) |
| `OnTriggerEnter` | package → +1, it rides on the robot; right station → +2, `EndEpisode()`; wrong station → −0.2 |

`Scripts/Environment/WarehouseArea.cs` is like `Spawner.cs` in *08 - RayPerceptionSensor*: it places the package, the station and the pallets at random.

The robot "sees" obstacles with a **`RayPerceptionSensor3D`** (21 rays all around, 12 m, tags Wall/Shelf/Obstacle/Package), as in the course's *RayPerceptionSensor* example. The 5 numbers are the "hard-coded inputs" that the rubric allows next to sensors.

Editor-only helpers (not part of the learning):
- `WarehouseBuilder` builds the scene from code.
- `ProjectChecks` runs the automatic checks.
- `EvaluateModel` tests a model and records the video.

## Questions you are likely to get about the design
- **Why the reward for getting closer?** The room is 24 × 18 m. Without it, a randomly driving robot almost never finds the package, so it would get no learning signal.
- **Why does the robot know the goal direction?** It cannot see through shelves, and in a real warehouse the robot would know where the package is.
- **Why does a crash end the episode?** As in the course example: a hard lesson, and it stops the robot from learning to push along walls.
- **Why a curriculum?** The task is too hard to learn from scratch with the racks. A first try failed: after 0.9 M steps it was still at 2 % success (problem P13). So the robot first learns the task in an open room (0.75 M steps), then the racks appear, then 2 and finally 4 pallets.
- **Why gamma 0.99 and not the course's 0.9?** A delivery takes 100–250 decisions. 0.9 only "looks" about 10 decisions ahead.
- **How are parallel environments done?** 8 room copies in the scene, plus `--num-envs 6` processes. All robots have the same behaviour name, so they train one shared network.

## PPO configuration and experiments
See [`ppo-params.md`](ppo-params.md) for every value. The two variations each change one value, both taken from the course's `config.yaml`:

| Run | Change | Question |
|---|---|---|
| E0 | – (lr 3e-4, 2 × 256 network) | baseline |
| E1 | learning rate 1e-4 | does a smaller step size learn more slowly or more stably? |
| E2 | 3 hidden layers | does a bigger network help? |

**Results (evaluation with racks + 4 pallets):**
- E0 learns the task: 67.5 % success.
- E1 and E2 learn the open room, then fail once the racks appear: 0 %.

So, for this task, the default learning rate beats the course's 1e-4, and a bigger network does not help.

**Final model (`E0_continued`):** E0 still got stuck behind racks in about 25 % of episodes, when the package was in the aisle behind a rack (problem P15). It was trained 3 M steps more at full difficulty, which raised success to **91.4 %** with 3.8 % timeouts. The demo video uses this model: the filmed robot delivers 8 of 8 packages.

The full results table and the TensorBoard comparison are in the README.

## The 15 sample questions, answered with this project as the example
1. **Building blocks of RL:** agent (the robot), environment (the warehouse), observation (rays + 5 numbers), action (3 speeds), reward (pickup, delivery, crash, time), policy (the neural network).
2. **Goal of an RL agent:** maximise the expected sum of discounted future rewards. Here that means delivering quickly without crashing.
3. **Reward hypothesis:** every goal can be expressed as maximising a cumulative scalar reward. "Deliver safely and fast" becomes +1/+2 for pickup and delivery, −1 for a crash, and a small time penalty.
4. **Markov property:** the next state depends only on the current state and action, not on the history. Our observation (rays, goal direction, speed, carrying flag) contains what the robot needs to decide, so it is close to Markov.
5. **Exploration vs exploitation:** trying new actions to find better ones, versus using what already works. In PPO this comes from the random (Gaussian) policy and the entropy bonus `beta`.
6. **Main types of RL algorithms:**
   - value-based (Q-learning, DQN)
   - policy-based (REINFORCE)
   - actor-critic (PPO, SAC)
   - also model-based vs model-free

   PPO is a model-free actor-critic method.
7. **Policy:** the mapping from observation to action (or to a probability distribution over actions). Ours is a neural network that outputs a Gaussian over the 3 actions.
8. **State and action spaces:** the sets of all possible observations and actions. Ours: 131 continuous inputs (126 ray values + 5 numbers) and 3 continuous actions.
9. **Grouping the spaces:** discrete or continuous; finite or infinite; low- or high-dimensional. Ours is continuous in both.
10. **Continuous vs discrete actions:** discrete means choosing one of N options (the course's "Dodge the ball": left/nothing/right). Continuous means real numbers in a range (ours: 3 speeds in [−1, 1]).
11. **Value function:** the expected return from a state (V) or from a state-action pair (Q). PPO's critic learns V, which is used to compute the advantages.
12. **Bellman equation:** V(s) = E[r + γ V(s′)], i.e. the immediate reward plus the discounted value of the next state. It lets values be learned step by step (bootstrapping). GAE in PPO uses it (`gamma`, `lambd`).
13. **Monte Carlo vs TD:**
    - Monte Carlo waits for the end of the episode and uses the real return.
    - TD updates after every step from the estimated value of the next state.
    - GAE (`lambd 0.95`) mixes the two.
14. **On-policy:** learns only from data collected by the current policy. PPO collects a buffer, updates, then throws the buffer away.
15. **Off-policy:** learns from data of other or older policies, for example from a replay buffer: Q-learning, DQN, SAC.

## Demo commands (to show live)
```bash
conda activate mlagents
tensorboard --logdir results          # then open http://localhost:6006
```
The demo video: `evaluation/demo/demo.mp4`.
