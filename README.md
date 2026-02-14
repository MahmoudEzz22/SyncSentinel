# SyncSentinel

A high-performance, asynchronous directory synchronization engine built with .NET and WPF. 

While cloud sync tools exist for consumers, **SyncSentinel** was built as an engineering exercise to solve complex, real-world backend challenges: **OS-level race conditions, thread-safe state management, I/O locks, and non-blocking background processing.**

## The Architecture
The core engine utilizes a decoupled **Producer-Consumer pattern** to ensure the UI thread remains perfectly fluid, even when processing thousands of rapid file system events.

* **Producer:** A highly-tuned `FileSystemWatcher` captures deep-tree directory events (Creates, Changes, Renames, Deletes).
* **Buffer:** Events are pushed into a thread-safe `System.Threading.Channels` queue, preventing memory bottlenecks during massive I/O spikes.
* **Consumer:** A background Task processes the queue asynchronously, executing disk operations and marshaling progress updates back to the UI via the `Dispatcher`.

## Technical Challenges Solved

### 1. The "Ghost Event" Race Condition (Queue Stacking)
**Problem:** The Windows OS fires multiple metadata events while a large file (e.g., a 2GB video) is actively being copied by the user, causing the app to queue and process the same file multiple times.
**Solution:** Implemented a thread-safe state tracker using `ConcurrentDictionary` and an **Async Debouncer** to filter duplicate OS noise, ensuring exact-once processing.

### 2. "File in Use" I/O Locks
**Problem:** Attempting to read a file the exact millisecond a user pastes it results in an `IOException` because the OS still holds the write lock.
**Solution:** Integrated **Polly** to implement an exponential backoff-and-retry policy (`WaitAndRetryAsync`). The engine gracefully yields and waits for the OS lock to release without crashing the consumer loop.

### 3. Deep Directory Mapping
**Problem:** Standard file watchers strip relative paths, dumping nested files into the root destination.
**Solution:** The engine dynamically resolves relative paths (`Path.GetRelativePath`) and executes recursive directory creation/deletion to perfectly mirror complex, multi-tiered folder structures.

## Tech Stack
* **Language/Framework:** C#, .NET 8, WPF
* **Concurrency:** `async/await`, `Task.Run`, `CancellationToken`
* **Messaging:** `System.Threading.Channels`
* **Resilience:** `Polly`
* **UI Pattern:** MVVM (CommunityToolkit.Mvvm) with Dynamic Resource Theming (Dark/Light Mode)

## Running the App
1. Clone the repository.
2. Open the solution in Visual Studio.
3. Build and Run. Select your Source and Destination folders to see the async engine in action.